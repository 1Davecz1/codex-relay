using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SchoolClient.Services;

namespace SchoolClient;

// Sidebar search, the context bar and the Code Sandbox panel.
public partial class MainWindow
{
    // ==================== Sidebar search ====================

    private ICollectionView ChatView => CollectionViewSource.GetDefaultView(_chats);

    private void SetUpSearch() =>
        ChatView.Filter = item => item is ChatSession chat && ChatSearch.Matches(chat, ChatFilterBox.Text);

    private void ChatFilter_Changed(object sender, TextChangedEventArgs e)
    {
        ChatFilterHint.Visibility = ChatFilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChatView.Refresh();
        ChatList.SelectedItem = ChatList.Items.Contains(_current) ? _current : null;
        NoMatchText.Visibility = ChatList.Items.Count == 0 && ChatFilterBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ==================== Context / token bar ====================

    private void UpdateContextBar()
    {
        int tokens = TokenEstimator.Estimate(_current);
        double percent = 100.0 * tokens / TokenEstimator.ContextLimit;
        ContextText.Text = $"Context: ~{TokenEstimator.Short(tokens)} / {TokenEstimator.Short(TokenEstimator.ContextLimit)} tokens";
        ContextPercent.Text = tokens > 0 && percent < 1 ? "<1%" : $"{Math.Min(percent, 100):0}%";
        ContextBar.Value = Math.Min(percent, 100);
        ContextBar.Foreground = Res(percent < 60 ? "Green" : percent < 85 ? "Amber" : "Red");
    }

    // ==================== Code Sandbox ====================

    private void Sandbox_Click(object sender, RoutedEventArgs e)
    {
        if (Sandbox.Visibility == Visibility.Visible) CloseSandbox();
        else OpenSandbox();
    }

    private void InspectCode(string code, string language)
    {
        HistoryOverlay.Visibility = Visibility.Collapsed;
        OpenSandbox();
        Sandbox.ShowCode(code, language);
    }

    private void OpenSandbox()
    {
        if (Sandbox.Visibility == Visibility.Visible) return;
        Sandbox.Width = 420;
        // Widen the window to make room (as far as the screen allows), so the chat keeps its size.
        _widenedBy = 0;
        var screen = SystemParameters.WorkArea; // of the main monitor
        if (WindowState == WindowState.Normal && Left + ActualWidth / 2 >= screen.Left && Left + ActualWidth / 2 <= screen.Right)
        {
            _widenedBy = Math.Max(0, Math.Min(Sandbox.Width, screen.Width - ActualWidth));
            Width = ActualWidth + _widenedBy;
            if (Left + Width > screen.Right) Left = Math.Max(screen.Left, screen.Right - Width);
        }
        // On a small screen the panel takes less of the chat.
        if (_widenedBy < Sandbox.Width) Sandbox.Width = Math.Clamp(ActualWidth + _widenedBy - 270 - 600, 340, 420);
        Sandbox.Visibility = Visibility.Visible;
        var slide = new TranslateTransform();
        Sandbox.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(Sandbox.Width, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase() });
    }

    private double _widenedBy;

    private void CloseSandbox()
    {
        if (Sandbox.Visibility != Visibility.Visible) return;
        Sandbox.Visibility = Visibility.Collapsed;
        if (WindowState == WindowState.Normal) Width = Math.Max(MinWidth, ActualWidth - _widenedBy);
        _widenedBy = 0;
    }
}
