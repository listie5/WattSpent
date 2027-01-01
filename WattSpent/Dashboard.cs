using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WattSpent.Core.Calculations;
using WattSpent.Hardware;
using WattSpent.ViewModels;

namespace WattSpent;

public partial class MainWindow
{
    private const string Unknown = "I don't know";
    private const string Custom = "Custom";
    private const string Manual = "Manual rate";
    private readonly string _settingsPath;
    private record Settings(string Provider, string Price, string Rating, string Grade, string? Country = null,
        string? ManualCurrency = null, string? ManualPrice = null, string? CustomWatts = null,
        int? AllowanceWatts = null, bool? CustomAllowance = null,
        string? AutoCountry = null, string? AutoPrice = null, bool? UseAverage = null,
        bool CountMonitors = false, int MonitorCount = 1, bool UseMonitorTotal = false, decimal? MonitorTotal = null);
    // Allow for brighter screens than the reference measurements. See the monitor help and README.
    private const int WattsPerMonitor = 30;
    private double? _monitorWatts = 0;

    private decimal? ReadMonitorTotal() =>
        decimal.TryParse(MonitorInput.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var watts) && watts > 0 ? watts : null;
    private readonly int _defaultAllowance = HardwareDetector.IsMobile() ? 5 : (int)ComponentPowerCalculator.DefaultAllowanceWatts;
    private int _allowanceWatts;
    private record Tariff(string Name, string Currency, double? Rate, string Source, string? Code = null);
    private record SourceInfo(string Label, string Url);
    private record PriceTable(Dictionary<string, SourceInfo> Sources, Tariff[] Countries);
    private PriceTable _table = new(new(), []);
    private readonly Dictionary<string, double> _presets = new();
    private Tariff Current { get; set; } = null!;
    private string _manualPrice = "";
    private const string Automatic = "Automatically detect";
    private bool IsAutomatic => Provider.SelectedItem is Automatic;
    private Tariff? _detected;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetUserDefaultGeoName(System.Text.StringBuilder name, int capacity);

    private Tariff? DetectTariff()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299)) return null;
        var name = new System.Text.StringBuilder(16);
        if (GetUserDefaultGeoName(name, name.Capacity) <= 0) return null;
        string code = name.ToString();
        return _table.Countries.FirstOrDefault(country => country.Rate.HasValue &&
            string.Equals(country.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsManual => Provider.SelectedItem is Manual;
    private string? _autoCountry;
    private string? _autoPrice;
    private string? _nationalSource;
    private bool IsNational => _nationalSource != null && Provider.SelectedItem as string == _nationalSource;
    private bool HasCustomRate => IsAutomatic && _detected != null && UseAverage.IsChecked != true;
    private string CurrencyCode => (string?)ManualCurrency.SelectedItem ?? _lastCurrency;
    private const string OwnCurrency = "Own currency";
    private string _lastCurrency = OwnCurrency;
    private string Currency => (IsManual ? CurrencyCode : IsAutomatic ? _detected?.Currency ?? "—" : Current.Currency) switch
    {
        "CZK" => "Kč", "EUR" => "€", "GBP" => "£", "PLN" => "zł",
        "UAH" => "₴", "TRY" => "₺", var code => code
    };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _cpuAt = -10, _gpuAt = -10, _started;
    private bool _suspended;
    private Session? _active;
    private Dictionary<string, double> _rates = new();
    private bool _changingPrice;

    [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(Settings))]
    [JsonSerializable(typeof(PriceTable))]
    [JsonSerializable(typeof(Dictionary<string, double>), TypeInfoPropertyName = "Providers")]
    [JsonSerializable(typeof(SessionEntry))]
    private partial class StorageJson : JsonSerializerContext { }

    private T? Load<T>(string path, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return ReadJson(stream, type);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Notice.Text = $"Could not load {Path.GetFileName(path)}. Check the file.";
            return null;
        }
    }

    private static T? ReadJson<T>(Stream stream, JsonTypeInfo<T> type)
    {
        // Keep support for BOM-marked UTF-16/32 files previously read by File.ReadAllText.
        Span<byte> prefix = stackalloc byte[2];
        int count = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (count == 2 && prefix is [0xff, 0xfe] or [0xfe, 0xff] or [0, 0])
        {
            using var reader = new StreamReader(stream, leaveOpen: true);
            return JsonSerializer.Deserialize(reader.ReadToEnd(), type);
        }
        return JsonSerializer.Deserialize(stream, type);
    }

    private T? LoadBundledData<T>(string name, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream($"Data.{name}")
                ?? throw new FileNotFoundException(name);
            return JsonSerializer.Deserialize(stream, type);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Notice.Text = $"Could not load bundled {name}.";
            return null;
        }
    }

    private void InitializeDashboard()
    {
        var saved = Load(_settingsPath, StorageJson.Default.Settings);
        _rates = LoadBundledData("providers.json", StorageJson.Default.Providers) ?? new();
        var table = LoadBundledData("electricity.json", StorageJson.Default.PriceTable);
        if (table is { Countries.Length: > 0, Sources: not null } &&
            table.Countries.All(c => c is { Name.Length: > 0, Currency.Length: 3, Rate: > 0 and <= 1_000_000,
                Source: not null } && table.Sources.GetValueOrDefault(c.Source) != null))
            _table = table;
        else
        {
            Notice.Text = "Country data unavailable. Enter a manual Czech rate.";
            _table = new(new(), [new Tariff("Czechia", "CZK", null, "")]);
        }
        Country.ItemsSource = _table.Countries;
        Country.SelectedValue = saved?.Country ?? "Czechia";
        if (Country.SelectedIndex < 0)
        {
            Country.SelectedIndex = 0;
            saved = null;
        }
        Current = (Tariff)Country.SelectedItem;
        Rating.ItemsSource = new[] { Unknown, "400","450","500","550","600","650","700","750",
            "800","850","900","1000","1200","1500","1600", Custom };
        CustomRating.Text = saved?.CustomWatts ?? "";
        Rating.SelectedItem = saved?.Rating;
        if (Rating.SelectedIndex < 0)
        {
            if (ParseWattage(saved?.Rating) is int watts)
            {
                Rating.SelectedItem = Custom;
                CustomRating.Text = watts.ToString(CultureInfo.InvariantCulture);
            }
            else Rating.SelectedItem = Unknown;
        }
        Grade.ItemsSource = PowerSupply.Curves.Keys;
        Grade.SelectedItem = saved?.Grade ?? "Gold";

        ManualCurrency.ItemsSource = _table.Countries.Select(c => c.Currency)
            .Where(code => code is not ("ALL" or "BAM")).Distinct().Order().Prepend(OwnCurrency).ToArray();
        _autoCountry = saved?.AutoCountry;
        _autoPrice = saved?.AutoPrice;
        UseAverage.IsChecked = saved?.UseAverage ??
            (saved?.Provider == Automatic && _autoPrice is null && !string.IsNullOrEmpty(saved.Price));
        UseAverage.Click += (_, _) => ApplyRateSource();
        _manualPrice = saved?.ManualPrice ?? (saved?.Provider == Manual ? saved.Price : "");
        ManualCurrency.SelectedItem = string.IsNullOrWhiteSpace(_manualPrice) ? OwnCurrency : saved?.ManualCurrency ?? OwnCurrency;
        if (ManualCurrency.SelectedIndex < 0) ManualCurrency.SelectedItem = OwnCurrency;
        _lastCurrency = (string)ManualCurrency.SelectedItem;
        ManualCurrency.SelectionChanged += (_, _) =>
        {
            if (ManualCurrency.SelectedItem is string code) _lastCurrency = code;
            UpdateRateLabels();
            RefreshSettings();
        };
        Provider.SelectionChanged += (_, _) =>
        {
            if (Provider.SelectedIndex < 0) return;
            if (IsAutomatic)
            {
                _detected = DetectTariff();
                if (_detected?.Code != _autoCountry) _autoPrice = null;
                _autoCountry = _detected?.Code;
            }
            ApplyRateSource();
        };
        Price.TextChanged += (_, _) =>
        {
            if (!_changingPrice && IsAutomatic)
                _autoPrice = Price.Text;
            else if (!_changingPrice && !IsNational)
            {
                _manualPrice = Price.Text;
                if (!IsManual)
                {
                    ManualCurrency.SelectedItem = OwnCurrency;
                    Provider.SelectedItem = Manual;
                }
            }
            RefreshSettings();
        };
        Country.SelectionChanged += (_, _) =>
        {
            if (Country.SelectedItem is Tariff match)
            {
                Current = match;
                SelectCountry();
            }
            else RefreshSettings();
        };
        EnableSearch(Country);
        EnableSearch(ManualCurrency);
        SelectCountry(saved?.Provider ?? Automatic);
        Rating.SelectionChanged += (_, _) => RefreshSettings();
        CustomRating.TextChanged += (_, _) => RefreshSettings();
        Grade.SelectionChanged += (_, _) => RefreshSettings();

        // Settings predating CustomAllowance used 35 W as the default on every device.
        const int legacyDefaultWatts = 35;
        _allowanceWatts = saved?.AllowanceWatts is >= 0 and int wattsSaved &&
            (saved.CustomAllowance ?? wattsSaved != legacyDefaultWatts)
            ? wattsSaved : _defaultAllowance;
        AllowanceInput.TextChanged += (_, _) =>
        {
            if (TryAllowance(out int watts))
            {
                _allowanceWatts = watts;
                if (DataContext is HardwareViewModel model) model.UpdateAllowance(watts);
            }
            AllowanceSummary.Text = $"{_allowanceWatts} W";
            RefreshSettings();
        };
        AllowanceInput.Text = _allowanceWatts.ToString(CultureInfo.InvariantCulture);
        MonitorCount.ItemsSource = Enumerable.Range(1, 9);
        MonitorCount.SelectedItem = saved?.MonitorCount is >= 1 and <= 9 ? saved.MonitorCount : 1;
        CountMonitors.IsChecked = saved?.CountMonitors ?? false;
        MonitorInput.Text = saved?.MonitorTotal is > 0 ? saved.MonitorTotal.ToString() : "";
        UseMonitorTotal.IsChecked = saved?.UseMonitorTotal == true && saved.MonitorTotal is > 0;
        UseMonitorTotal.Checked += (_, _) => RefreshMonitors();
        UseMonitorTotal.Unchecked += (_, _) => RefreshMonitors();
        MonitorInput.TextChanged += (_, _) => RefreshMonitors();
        CountMonitors.Checked += (_, _) => RefreshMonitors();
        CountMonitors.Unchecked += (_, _) => RefreshMonitors();
        MonitorCount.SelectionChanged += (_, _) => RefreshMonitors();
        RefreshMonitors();
        SetEditor(RateEditor, RateEdit, Rate() is null);
        SetEditor(SupplyEditor, SupplyEdit, saved is null || Supply() is null);
        _timer.Tick += (_, _) => RefreshPower();
        _timer.Start();
        RefreshSettings();
    }

    private void ResetSettings(object sender, RoutedEventArgs e)
    {
        if (_active != null || MessageBox.Show(this,
            "Reset electricity, power supply and other component settings? Session history will be kept.",
            "Reset settings", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        RestoreDefaults();
    }

    private void RestoreDefaults()
    {
        Country.SelectedValue = "Czechia";
        if (Country.SelectedIndex < 0) Country.SelectedIndex = 0;
        ManualCurrency.SelectedItem = OwnCurrency;
        _manualPrice = "";
        _autoPrice = null;
        UseAverage.IsChecked = false;
        SelectCountry(Automatic);
        Rating.SelectedItem = Unknown;
        CustomRating.Clear();
        Grade.SelectedItem = "Gold";
        AllowanceInput.Text = _defaultAllowance.ToString(CultureInfo.InvariantCulture);
        SetEditor(SupplyEditor, SupplyEdit, false);
        SetEditor(AllowanceEditor, AllowanceEdit, false);
        CountMonitors.IsChecked = false;
        MonitorCount.SelectedItem = 1;
        UseMonitorTotal.IsChecked = false;
        MonitorInput.Clear();
        SetEditor(MonitorEditor, MonitorEdit, false);
        SetEditor(RateEditor, RateEdit, true);
        SaveSettings();
        Provider.Focus();
    }

    private void RefreshMonitors()
    {
        bool enabled = CountMonitors.IsChecked == true;
        bool custom = UseMonitorTotal.IsChecked == true;
        UseMonitorTotal.IsEnabled = enabled;
        MonitorCount.IsEnabled = enabled && !custom;
        MonitorInput.IsEnabled = enabled && custom;
        MonitorEstimate.Text = custom
            ? "Enter the combined watts for all external monitors. Exclude them from Other components."
            : $"Estimated {WattsPerMonitor} W per external monitor";
        _monitorWatts = !enabled ? 0 : custom ? (double?)ReadMonitorTotal()
            : (int)MonitorCount.SelectedItem * WattsPerMonitor;
        HardwareMonitorLabel.Text = !enabled ? "Monitors" : custom ? "Monitors (custom)" : "Monitors (estimated)";
        HardwareMonitorPower.Text = !enabled ? "Off" : _monitorWatts is double watts ? $"{watts:F2} W" : "—";
        MonitorSummary.Text = !enabled ? "Off" : !_monitorWatts.HasValue ? "Enter total watts"
            : custom ? $"{_monitorWatts} W total" : $"Estimated {_monitorWatts} W total";
        RefreshSettings();
    }

    private bool TryAllowance(out int watts) =>
        int.TryParse(AllowanceInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out watts);

    private static void SetEditor(Grid editor, Button button, bool open)
    {
        editor.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        button.Content = open ? "Done" : "Edit";
        if (open && editor.IsLoaded) editor.BringIntoView();
    }

    private void ToggleHelp(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        var help = button == CostInfo ? CostHelp : button == MonitorInfo ? MonitorHelp : AllowanceHelp;
        bool expanded = button.IsChecked == true;
        ToolTipService.SetIsEnabled(button, !expanded);
        help.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (expanded) help.BringIntoView();
    }

    private void ToggleEditor(object sender, RoutedEventArgs e)
    {
        var editor = sender == RateEdit ? RateEditor : sender == SupplyEdit ? SupplyEditor :
            sender == MonitorEdit ? MonitorEditor : AllowanceEditor;
        bool opening = editor.Visibility != Visibility.Visible;
        if (!opening && editor == MonitorEditor && !_monitorWatts.HasValue)
        {
            MonitorInput.Focus();
            return;
        }
        if (!opening && editor == AllowanceEditor && !TryAllowance(out _))
        {
            AllowanceInput.Focus();
            return;
        }
        if (!opening && ((editor == RateEditor && Rate() is null) || (editor == SupplyEditor && Supply() is null)))
        {
            if (editor == RateEditor) Provider.Focus();
            else if (Rating.SelectedItem is Custom && ParseWattage(CustomRating.Text) is null) CustomRating.Focus();
            else Grade.Focus();
            return;
        }
        SetEditor(editor, (Button)sender, opening);
        if (opening && editor == AllowanceEditor)
        {
            AllowanceInput.Focus();
            AllowanceInput.SelectAll();
        }
        if (!opening) SaveSettings();
    }

    private static void OpenOnEditorClick(ComboBox box)
    {
        // WPF can handle the first click while moving focus into an editable ComboBox.
        box.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || box.IsDropDownOpen ||
                box.Template.FindName("PART_EditableTextBox", box) is not TextBox editor ||
                e.OriginalSource is not Visual source ||
                (source != editor && !editor.IsAncestorOf(source))) return;

            e.Handled = true;
            editor.Focus();
            box.IsDropDownOpen = true;
            editor.SelectAll();
        }), handledEventsToo: true);
    }

    private static void EnableSearch(ComboBox box)
    {
        static string Label(object item) => item is Tariff tariff ? tariff.Name : (string)item;
        object last = box.SelectedItem;
        bool changing = false;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem != null) last = box.SelectedItem;
        };

        box.ApplyTemplate();
        var editor = (TextBox)box.Template.FindName("PART_EditableTextBox", box);
        OpenOnEditorClick(box);

        editor.TextChanged += (_, _) =>
        {
            if (changing || (box.SelectedItem != null && editor.Text == Label(box.SelectedItem))) return;
            string query = editor.Text;
            int caret = editor.CaretIndex;
            changing = true;
            try
            {
                box.SelectedIndex = -1;
                box.Items.Filter = item => Label(item).StartsWith(query, StringComparison.OrdinalIgnoreCase);
                if (editor.IsKeyboardFocused) box.IsDropDownOpen = true;
                box.Text = editor.Text = query;
                editor.CaretIndex = caret;
            }
            finally { changing = false; }
        };

        void EndSearch()
        {
            if (changing || box.Items.Filter is null) return;
            changing = true;
            try
            {
                box.Items.Filter = null;
                box.SelectedItem = last;
                box.Text = Label(last);
            }
            finally { changing = false; }
        }

        box.DropDownClosed += (_, _) => EndSearch();
        box.LostKeyboardFocus += (_, _) =>
        {
            if (!box.IsDropDownOpen && !box.IsKeyboardFocusWithin) EndSearch();
        };
    }

    private void ApplyRateSource()
    {
        UpdateRateLabels();
        _changingPrice = true;
        Price.Text = IsAutomatic
            ? (HasCustomRate ? _autoPrice ?? "" : _detected?.Rate?.ToString(CultureInfo.CurrentCulture) ?? "")
            : IsManual ? _manualPrice : _presets[(string)Provider.SelectedItem].ToString(CultureInfo.CurrentCulture);
        _changingPrice = false;
        RefreshSettings();
    }

    private void UpdateRateLabels()
    {
        CountryPanel.Visibility = IsManual ? Visibility.Collapsed : Visibility.Visible;
        CurrencyPanel.Visibility = IsManual ? Visibility.Visible : Visibility.Collapsed;
        UseAverage.Visibility = IsAutomatic && _detected != null ? Visibility.Visible : Visibility.Collapsed;
        Price.IsReadOnly = IsNational || (IsAutomatic && !HasCustomRate);
        PriceEditor.Visibility = Price.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        FixedPrice.Visibility = Price.IsReadOnly ? Visibility.Visible : Visibility.Collapsed;
        PriceHint.Text = IsAutomatic ? "Enter rate or choose national avg." : "Enter rate";
        Country.Visibility = IsAutomatic ? Visibility.Collapsed : Visibility.Visible;
        DetectedCountry.Visibility = IsAutomatic ? Visibility.Visible : Visibility.Collapsed;
        DetectedCountry.Text = _detected?.Name ?? "—";
        DetectionWarning.Visibility = IsAutomatic && _detected is null ? Visibility.Visible : Visibility.Collapsed;
        PriceLabel.Text = $"{Currency} / kWh";
        if (SessionRate.Text.Length == 0) UpdateCostLabels();
    }

    private void UpdateCostLabels()
    {
        CostLabel.Text = $"Estimated session cost ({Currency})";
        SessionCostLabel.Text = $"Est. cost ({Currency})";
    }

    private void SelectCountry(string? source = null)
    {
        Provider.Items.Clear();
        _presets.Clear();
        Provider.Items.Add(Automatic);
        Provider.Items.Add(Manual);
        _nationalSource = null;
        if (Current.Rate is double rate)
        {
            _nationalSource = Current.Source switch
            {
                "ElCom" => "National median",
                "Ukraine" => "Standard tariff",
                "DESNZ" => "Bill estimate",
                _ => "National average"
            };
            _presets.Add(_nationalSource, rate);
        }
        // Existing provider entries are in CZK and must never carry over to another currency.
        if (Current.Currency == "CZK")
            foreach (var (name, price) in _rates)
                if (!string.IsNullOrWhiteSpace(name) && name != Manual && price is >= 0 and <= 1_000_000)
                    _presets.TryAdd(name, price);
        foreach (var name in _presets.Keys) Provider.Items.Add(name);
        Provider.SelectedItem = source is null
            ? _nationalSource ?? Manual
            : Provider.Items.Contains(source) ? source : Manual;
        RefreshSettings();
    }

    private void SaveSettings()
    {
        if (!_monitorWatts.HasValue || Supply() is null || (!string.IsNullOrWhiteSpace(Price.Text) && Rate() is null)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var settings = new Settings((string)Provider.SelectedItem, Price.Text, (string)Rating.SelectedItem,
                Grade.SelectedItem as string ?? "Gold", Current.Name,
                CurrencyCode, _manualPrice, ParseWattage(CustomRating.Text)?.ToString(CultureInfo.InvariantCulture),
                _allowanceWatts, _allowanceWatts != _defaultAllowance, _autoCountry, _autoPrice, UseAverage.IsChecked,
                CountMonitors.IsChecked == true, (int)MonitorCount.SelectedItem,
                UseMonitorTotal.IsChecked == true, ReadMonitorTotal());
            File.WriteAllBytes(_settingsPath + ".tmp", JsonSerializer.SerializeToUtf8Bytes(settings, StorageJson.Default.Settings));
            File.Move(_settingsPath + ".tmp", _settingsPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice.Text = "Settings could not be saved.";
        }
    }

    private double? Rate() =>
        double.TryParse(Price.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var rate) && rate is >= 0 and <= 1_000_000 ? rate : null;

    private PowerSupply? Supply()
    {
        var rating = (string?)Rating.SelectedItem;
        if (rating == Unknown) return new PowerSupply(0, "");
        return ParseWattage(rating == Custom ? CustomRating.Text : rating) is int watts &&
            Grade.SelectedItem is string grade
            ? new PowerSupply(watts, grade) : null;
    }

    private static int? ParseWattage(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int watts) && watts > 0
            ? watts : null;

    private void HandleSleepTransition(bool suspended)
    {
        _suspended = suspended;
        if (suspended) _nextCheckpoint = 0;
        Interlocked.Increment(ref _powerGeneration);
        _cpuAt = _gpuAt = double.NegativeInfinity;
        RefreshPower();
    }

    private PowerSupply? _supply;
    private bool _canStart;

    private string RateSourceDescription => IsAutomatic
        ? $"{_detected?.Name} · {(HasCustomRate ? "Custom rate" : "National average")}"
        : $"{Current.Name} · {Provider.SelectedItem}";

    private void RefreshSettings()
    {
        var supply = _supply = Supply();
        var rate = Rate();
        bool validAllowance = TryAllowance(out _);
        _canStart = rate.HasValue && validAllowance && _monitorWatts.HasValue &&
            (IsManual ? ManualCurrency : Country).SelectedItem != null;
        string source = IsManual ? Manual : RateSourceDescription;
        RateSummary.Text = IsAutomatic && rate is null ? Automatic : rate is null ? "Enter a rate" : $"{rate} {Currency}/kWh  ·  {source}";
        SupplySummary.Text = supply switch
        {
            null => "Check PSU settings",
            { Watts: 0 } => "Unknown  ·  88% assumed",
            _ => $"{supply.Watts} W  ·  80 PLUS {supply.Grade}"
        };
        Hint.Text = !_monitorWatts.HasValue ? "Enter a positive total wattage for your monitors."
            : !validAllowance ? "Enter zero or a positive whole number of watts for other components."
            : Rating.SelectedItem is Custom && ParseWattage(CustomRating.Text) is null
            ? "Enter the PSU’s rated wattage as a positive whole number."
            : supply is null ? "Choose a PSU rating and certification."
            : IsAutomatic && _detected is null ? ""
            : rate is null ? "Enter your price per kWh to start."
            : (HasCustomRate ? "Using your custom electricity rate. "
                : IsAutomatic ? $"{_table.Sources[_detected!.Source].Label}. "
                : IsNational
                ? $"{_table.Sources[Current.Source].Label}. "
                : !IsManual ? "Provider estimate. Edit to override. " : "")
              + (supply.Watts == 0 ? "" : "Using 230 V EU efficiency estimates.");

        RefreshPower();
    }

    private bool DashboardVisible => IsVisible && WindowState != WindowState.Minimized;

    // Cache only presentation inputs. Sampling and checkpointing must run on every tick.
    private struct DisplayValues
    {
        public CultureInfo? Culture;
        public double? Wall, Losses, Peak, Average, Energy, Cost, Skipped;
        public long? Seconds;
    }

    private DisplayValues _shown;

    private static void ShowNumber(TextBlock target, ref double? previous, double? value, Func<double, string> format)
    {
        if (previous == value && (value.HasValue || target.Text == "—")) return;
        previous = value;
        target.Text = value is double number ? format(number) : "—";
    }

    private double? RefreshPower(bool render = true)
    {
        double now = _clock.Elapsed.TotalSeconds;
        bool display = render && DashboardVisible;
        if (!display && _active is null) return null;

        var supply = _supply;
        double? wall = null;
        double? losses = null;
        string info = _suspended ? "Monitoring paused" :
            supply is null ? "Check PSU settings" : "Waiting for complete readings";
        if (!_suspended && supply is not null && now - _cpuAt <= 3 &&
            DataContext is HardwareViewModel { InternalWatts: double power } model &&
            (model.IntegratedOnly || now - _gpuAt <= 3))
        {
            if (supply.Efficiency(power) is double efficiency)
            {
                wall = power / efficiency;
                losses = wall - power;
                wall += _monitorWatts;
                if (display)
                {
                    string load = supply.Watts == 0 ? "Unknown PSU" : $"Load {power / supply.Watts:P1}";
                    info = $"{load}   ·   Est. efficiency {efficiency:P1}";
                }
            }
            else info = "Above PSU rating — check wattage";
        }

        if (display)
        {
            (DataContext as HardwareViewModel)?.PublishReadings();
            if (!ReferenceEquals(_shown.Culture, CultureInfo.CurrentCulture))
                _shown = new DisplayValues { Culture = CultureInfo.CurrentCulture };
            if (SupplyInfo.Text != info) SupplyInfo.Text = info;
            ShowNumber(Losses, ref _shown.Losses, losses, static n => $"{n:F2} W");
            ShowNumber(Wall, ref _shown.Wall, wall, static n => $"{n:F1} W");
            Toggle.IsEnabled = _active != null || (_canStart && wall.HasValue);
        }

        if (_active is { } session)
        {
            var elapsed = now - _started;
            session.Sample(elapsed, wall);
            if (elapsed >= _nextCheckpoint)
                SaveSession(session, interrupted: true);
            if (!display) return wall;
            var duration = TimeSpan.FromSeconds(elapsed);
            long seconds = duration.Ticks / TimeSpan.TicksPerSecond;
            if (_shown.Seconds != seconds)
            {
                _shown.Seconds = seconds;
                DurationValue.Text = $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
            }
            ShowNumber(Average, ref _shown.Average, session.Seconds > 0 ? session.Average : null, static n => $"{n:F1} W");
            ShowNumber(Peak, ref _shown.Peak, session.Peak, static n => $"{n:F1} W");
            ShowNumber(Energy, ref _shown.Energy, session.Seconds > 0 ? session.Energy : null, static n => $"{n:F6}");
            ShowNumber(Cost, ref _shown.Cost, session.Seconds > 0 ? session.Cost : null, static n => $"{n:F4}");
            if (session.Skipped > 0 && _shown.Skipped != session.Skipped)
            {
                _shown.Skipped = session.Skipped;
                string skipped = session.Skipped < 0.1 ? "<0.1" : $"{session.Skipped:F1}";
                Limitations.Text = $"Skipped time · {skipped} s  •  Energy, cost, and average power cover measured intervals only.";
            }
        }
        return wall;
    }

    private void ToggleSession(object sender, RoutedEventArgs e)
    {
        var wall = RefreshPower();
        if (_active is null)
        {
            if (!_canStart || wall is null || Rate() is not double rate) return;
            SaveSettings();
            _started = _clock.Elapsed.TotalSeconds;
            _sessionStart = DateTimeOffset.Now;
            _sessionId = Guid.NewGuid().ToString("N");
            _nextCheckpoint = 0;
            _active = new Session(rate);
            _shown = default;
            Limitations.Text = "";
            _active.Sample(0, wall);
            SetEditor(RateEditor, RateEdit, false);
            SetEditor(SupplyEditor, SupplyEdit, false);
            SetEditor(AllowanceEditor, AllowanceEdit, false);
            SetEditor(MonitorEditor, MonitorEdit, false);
            UpdateCostLabels();
            SessionRate.Text = IsManual ? $"Manual rate · {rate} {Currency}/kWh"
                : $"{RateSourceDescription} · {rate} {Currency}/kWh" + (HasCustomRate ? "" : " (estimate)");
            SessionTitle.Text = "Session running";
            Toggle.Content = "Stop session";
        }
        else
        {
            FinishSession();
            SessionTitle.Text = "Session completed";
            CostLabel.Text = $"Last session · estimated cost ({Currency})";
            Toggle.Content = "Start session";
        }
        ResetButton.IsEnabled = RateEdit.IsEnabled = SupplyEdit.IsEnabled = AllowanceEdit.IsEnabled = MonitorEdit.IsEnabled = _active is null;
        RefreshPower();
    }
}

