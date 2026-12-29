using System.Windows;
using Forms = System.Windows.Forms;

namespace WattWatch;

public partial class MainWindow
{
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _trayMenu;

    private void MinimiseToTray(object sender, RoutedEventArgs e)
    {
        if (_tray == null)
        {
            using var iconStream = Application.GetResourceStream(new Uri("Assets/WattWatch.ico", UriKind.Relative)).Stream;
            _trayMenu = new Forms.ContextMenuStrip();
            _trayMenu.Items.Add("Open WattWatch", null, (_, _) => RestoreFromTray());
            _trayMenu.Items.Add("Exit", null, (_, _) => Dispatcher.InvokeAsync(Close));
            _tray = new Forms.NotifyIcon
            {
                Icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize),
                Text = "WattWatch",
                ContextMenuStrip = _trayMenu
            };
            _tray.MouseClick += (_, args) =>
            {
                if (args.Button == Forms.MouseButtons.Left) RestoreFromTray();
            };
        }
        _tray.Visible = true;
        Hide();
    }

    private void RestoreFromTray()
    {
        Show();
        Activate();
        if (_tray != null) _tray.Visible = false;
    }
}
