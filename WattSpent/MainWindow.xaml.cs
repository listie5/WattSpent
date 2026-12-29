using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WattSpent.Hardware;
using WattSpent.Hardware.Interfaces;
using WattSpent.ViewModels;

namespace WattSpent;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _shutdown = new();
    private Task _monitoring = Task.CompletedTask;
    private HwndSource? _windowSource;
    private int _powerGeneration;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _windowSource = PresentationSource.FromVisual(this) as HwndSource;
        _windowSource?.AddHook(HandlePowerMessage);
    }

    private nint HandlePowerMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WmPowerBroadcast = 0x0218;
        const int Suspend = 0x0004;
        const int ResumeAutomatic = 0x0012;
        if (message == WmPowerBroadcast && (wParam == Suspend || wParam == ResumeAutomatic))
            HandleSleepTransition(wParam == Suspend);

        return 0;
    }

    public MainWindow() : this(SettingsPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
    {
    }

    internal static string SettingsPath(string root)
    {
        var current = Path.Combine(root, "WattSpent");
        var previous = Path.Combine(root, "WattWatch");
        // Keep settings and session history together for existing beta users.
        if (!Directory.Exists(current) && Directory.Exists(previous))
        {
            try
            {
                Directory.Move(previous, current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!Directory.Exists(current)) return Path.Combine(previous, "settings.json");
            }
        }
        return Path.Combine(current, "settings.json");
    }

    internal MainWindow(string settingsPath)
    {
        _settingsPath = settingsPath;
        InitializeComponent();
        UpdateAccent();
        InitializeDashboard();
        RecoverSessions();
        Loaded += OnLoaded;
        IsVisibleChanged += (_, _) => { if (DashboardVisible) RefreshPower(); };
        StateChanged += (_, _) => { if (DashboardVisible) RefreshPower(); };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty && IsInitialized)
            UpdateAccent();
    }

    private void UpdateAccent()
    {
        // Fluent updates the window background when Windows changes its app theme.
        bool dark = Background is SolidColorBrush brush && brush.Color.G < 128;
        Resources["Teal"] = new SolidColorBrush(dark ? Color.FromRgb(92, 216, 218) : Color.FromRgb(0, 119, 128));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        var snapshot = await Task.Run(HardwareDetector.Detect);
        if (_shutdown.IsCancellationRequested)
            return;

        var gpuMonitor = MonitorSelector.CreateGpu(snapshot);
        var viewModel = new HardwareViewModel(snapshot, gpuMonitor?.Scope ?? GpuPowerScope.Unknown, _allowanceWatts);
        DataContext = viewModel;
        var cpu = CreateProgress(viewModel.UpdateCpuPower, cpu: true);
        var token = _shutdown.Token;
        var cpuTask = Task.Run(async () =>
        {
            using var monitor = MonitorSelector.CreateCpu();
            await PollAsync(monitor.ReadPackagePower, cpu, token);
        });

        if (gpuMonitor is null)
        {
            viewModel.UpdateGpuPower(PowerReading.Unsupported);
            _monitoring = cpuTask;
            return;
        }

        var gpu = CreateProgress(reading => viewModel.UpdateGpuPower(reading, gpuMonitor.Scope), cpu: false);
        var gpuTask = Task.Run(async () =>
        {
            using (gpuMonitor)
                await PollAsync(gpuMonitor.ReadPower, gpu, token);
        });
        _monitoring = Task.WhenAll(cpuTask, gpuTask);
    }

    private readonly record struct Sample(int Generation, double At, PowerReading Reading);

    private IProgress<Sample> CreateProgress(Action<PowerReading> update, bool cpu) =>
        new Progress<Sample>(sample =>
        {
            if (_shutdown.IsCancellationRequested) return;
            // Unsupported is terminal. Polling stops, so no later sample can replace it.
            if (sample.Reading.Status != PowerReadingStatus.Unsupported &&
                (_suspended || sample.Generation != _powerGeneration || _clock.Elapsed.TotalSeconds - sample.At > 3))
                return;

            update(sample.Reading);
            if (cpu) _cpuAt = sample.At;
            else _gpuAt = sample.At;
            RefreshPower(render: false);
        });

    private async Task PollAsync(Func<PowerReading> read, IProgress<Sample> progress,
        CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int previousGeneration = 0;
        try
        {
            do
            {
                int generation = Volatile.Read(ref _powerGeneration);
                var reading = read();
                if (generation != Volatile.Read(ref _powerGeneration)) continue;

                // The first sample after a power transition can cover time before it.
                if (generation != previousGeneration && reading.Status != PowerReadingStatus.Unsupported)
                    reading = PowerReading.Unavailable;
                previousGeneration = generation;
                progress.Report(new Sample(generation, _clock.Elapsed.TotalSeconds, reading));
                if (reading.Status == PowerReadingStatus.Unsupported)
                    return;
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The window is closing.
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _monitoring.IsCompleted)
            return;

        // Let both workers release their sensors before WPF shuts down.
        e.Cancel = true;
        if (_shutdown.IsCancellationRequested)
            return;

        _shutdown.Cancel();
        await _monitoring;
        await Task.Yield();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _windowSource?.RemoveHook(HandlePowerMessage);
        _timer.Stop();
        if (_active != null)
        {
            RefreshPower();
            FinishSession();
        }
        var trayIcon = _tray?.Icon;
        _tray?.Dispose();
        trayIcon?.Dispose();
        _trayMenu?.Dispose();
        SaveSettings();
        _shutdown.Cancel();
        _shutdown.Dispose();
        base.OnClosed(e);
    }
}
