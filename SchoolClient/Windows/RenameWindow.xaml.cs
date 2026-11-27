using System.Windows;

namespace SchoolClient;

public partial class RenameWindow : Window
{
    public string NewTitle => TitleBox.Text.Trim();

    public RenameWindow(string currentTitle)
    {
        InitializeComponent();
        TitleBox.Text = currentTitle;
        Loaded += (_, _) => { TitleBox.Focus(); TitleBox.SelectAll(); };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (NewTitle.Length > 0) DialogResult = true;
    }
}
