using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolClient.Services;

namespace SchoolClient;

public partial class InjectWindow : Window
{
    private readonly string _code;
    private static string _lastFolder = FileInjector.Presets[0];

    private static string LocalFallback => Path.Combine(AppPaths.Root, "Injected") + @"\";

    public string? SavedPath { get; private set; }

    public InjectWindow(string language, string code)
    {
        InitializeComponent();
        _code = code;
        FileNameBox.Text = FileInjector.SuggestName(language, code);

        // When X: can't be reached, offer a local folder (selected and labelled, so it's never a surprise).
        var folders = FileInjector.Presets.ToList();
        if (!Directory.Exists(@"X:\"))
        {
            folders.Add(LocalFallback);
            if (_lastFolder.StartsWith("X:")) _lastFolder = LocalFallback;
            ErrorText.Text = "X: is offline. The local folder is selected instead.";
            ErrorText.Visibility = Visibility.Visible;
        }

        foreach (string preset in folders)
        {
            PresetPanel.Children.Add(new RadioButton
            {
                GroupName = "Folder",
                Content = preset,
                Tag = preset,
                IsChecked = preset == _lastFolder,
                Foreground = (System.Windows.Media.Brush)FindResource("Text"),
                Margin = new Thickness(0, 3, 0, 3),
            });
        }
        if (!folders.Contains(_lastFolder))
        {
            CustomRadio.IsChecked = true;
            CustomPath.Text = _lastFolder;
        }
    }

    private string SelectedFolder => CustomRadio.IsChecked == true
        ? CustomPath.Text.Trim()
        : PresetPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "";

    private void CustomPath_GotFocus(object sender, RoutedEventArgs e) => CustomRadio.IsChecked = true;

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) != true) return;
        CustomPath.Text = dialog.FolderName;
        CustomRadio.IsChecked = true;
    }

    private void Inject_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string folder = SelectedFolder, name = FileNameBox.Text.Trim();
            if (FileInjector.IsValidFileName(name) && File.Exists(Path.Combine(folder, name))
                && MessageBox.Show(this, $"{name} already exists in {folder}. Replace it?", "Replace file", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            SavedPath = FileInjector.Write(folder, name, _code);
            _lastFolder = folder;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
