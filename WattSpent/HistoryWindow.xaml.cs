using System.IO;
using System.Windows;

namespace WattSpent;

public partial class HistoryWindow : Window
{
    private readonly List<SessionEntry> _sessions;

    public HistoryWindow(List<SessionEntry> sessions)
    {
        InitializeComponent();
        _sessions = sessions;
        Entries.ItemsSource = sessions;
        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        ClearButton.IsEnabled = _sessions.Count > 0;
        Empty.Visibility = _sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DeleteSession(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SessionEntry entry } &&
            Confirm($"Permanently delete the session from {entry.Started:G}?"))
            DeleteEntries([entry]);
    }

    private void ClearHistory(object sender, RoutedEventArgs e)
    {
        if (Confirm($"Permanently delete all sessions shown in History ({_sessions.Count})? Settings and running sessions will be kept."))
            DeleteEntries(_sessions.ToArray());
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "Session history", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void DeleteEntries(SessionEntry[] entries)
    {
        int failed = 0;
        foreach (var entry in entries)
        {
            try
            {
                File.Delete(entry.FilePath);
                _sessions.Remove(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }
        Entries.Items.Refresh();
        UpdateEmptyState();
        if (failed > 0)
            MessageBox.Show(this, $"Could not delete {failed} session(s). Check file permissions and try again.",
                "Session history", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
