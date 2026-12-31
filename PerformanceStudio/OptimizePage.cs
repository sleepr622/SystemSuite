using System.Windows;
using System.Windows.Automation;

namespace PerformanceStudio;

internal sealed record ReportRow(string Name, string Detail, string Value)
{
    public override string ToString() => $"{Name}, {Detail}, {Value}";
}

internal sealed record StartupRow(string Name, string Detail, string Value, string Action, object? Target)
{
    public Visibility ActionVisibility => Target == null ? Visibility.Collapsed : Visibility.Visible;
    public string ActionName => $"{Action} {Name}";
    public override string ToString() => $"{Name}, {Detail}, {Value}";
}

// Scans when opened or refreshed, never on a timer. The only change it can make is turning off a verified,
// approved app in the current user's startup entries after a confirmation, and undoing that.
public partial class MainWindow
{
    private bool _optimize, _scanning, _scanAgain, _changing;
    private readonly StartupChanges _changes = new(new RegistryStartupStore(), new ChangeLog(ChangeLog.DefaultPath));

    private void TogglePage(object sender, RoutedEventArgs e)
    {
        _optimize = !_optimize;
        var dashboard = _optimize ? Visibility.Collapsed : Visibility.Visible;
        TopCards.Visibility = MiddleCards.Visibility = TempCard.Visibility = GpuCard.Visibility = dashboard;
        OptimizePanel.Visibility = _optimize ? Visibility.Visible : Visibility.Collapsed;
        PageButton.Content = _optimize ? "Dashboard" : "Optimize";
        Scroller.ScrollToTop();
        ScanIfOpen();
    }

    private async void ScanIfOpen()
    {
        if (!_optimize) return;
        if (_scanning) { _scanAgain = true; return; }
        _scanning = true;
        Put(ScanBox, "Scanning…");
        try
        {
            var memory = Task.Run(() => Try(() => (OptimizeReader.Totals(), OptimizeReader.Apps(8))));
            var startup = Task.Run(() => Try(ReadStartup));
            var optional = Task.Run(() => Try(OptimizeReader.OptionalApps));
            await Task.WhenAll(memory, startup, optional);
            if (_stop.IsCancellationRequested) return;
            ShowMemory(await memory);
            ShowStartup(await startup);
            ShowOptional(await optional);
            Put(ScanBox, $"Scanned {DateTime.Now:HH:mm:ss}   ·   Refresh to scan again");
        }
        finally { _scanning = false; }
        if (_scanAgain) { _scanAgain = false; ScanIfOpen(); }
    }

    private (StartupEntry[] Entries, (ChangeRecord Record, bool CanUndo)[] Off, ChangeRecord[] Unsettled, string? Error) ReadStartup()
    {
        var history = _changes.Recover();
        return (OptimizeReader.Startup(), history.Records.Where(_changes.StillOff).Reverse().Select(r => (r, _changes.CanUndo(r))).ToArray(), StartupChanges.Unsettled(history.Records, DateTime.UtcNow), history.Error);
    }

    private async void StartupAction(object sender, RoutedEventArgs e)
    {
        if (_changing || (sender as FrameworkElement)?.DataContext is not StartupRow { Target: { } target }) return;
        _changing = true;
        try
        {
            ChangeResult result;
            if (target is ChangeRecord record) result = await Task.Run(() => _changes.Undo(record.Id));
            else if (target is StartupEntry { Place: { } place, Key: { } key })
            {
                var preview = await Task.Run(() => _changes.Preview(place, key));
                if (MessageBox.Show(this, preview.Summary, $"Turn off {OptimizeLogic.FriendlyName(key)} at sign-in?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    Put(StartupMessage, "Nothing was changed.");
                    return;
                }
                result = await Task.Run(() => _changes.Apply(preview));
            }
            else return;
            Put(StartupMessage, result.Record is { } done && result.Ok ? $"{OptimizeLogic.FriendlyName(done.Name)}: {result.Message}" : result.Message);
        }
        catch (ChangeRefusedException refused) { Put(StartupMessage, refused.Message); }
        catch (Exception error) { Put(StartupMessage, $"Couldn't finish: {error.GetType().Name}. Refresh to see the current state."); }
        finally
        {
            _changing = false;
            StartupMessage.Visibility = Visibility.Visible;
            ScanIfOpen();
        }
    }

    private static (T? Value, string? Error) Try<T>(Func<T> read)
    {
        try { return (read(), null); }
        catch (Exception e) { return (default, $"Unavailable: {e.GetType().Name}"); }
    }

    private void ShowMemory(((MemoryTotals Totals, AppMemory[] Apps) Value, string? Error) result)
    {
        var (value, error) = result;
        var m = value.Totals;
        Put(MemorySummary, error ?? $"{OptimizeLogic.Size(m.Used)} of {OptimizeLogic.Size(m.Total)} RAM in use   ·   {OptimizeLogic.Size(m.Cache)} file cache, mostly reusable   ·   {OptimizeLogic.Size(m.Committed)} of {OptimizeLogic.Size(m.Limit)} committed");
        Put(MemoryAdviceBox, error == null ? OptimizeLogic.MemoryAdvice(m) : "Refresh to try again.");
        MemoryRows.ItemsSource = error != null ? null : value.Apps.Select(a => new ReportRow(a.Name, a.Count == 1 ? "1 process" : $"{a.Count} processes", (a.Ram is { } ram ? $"{OptimizeLogic.Size(ram)} in RAM" : "RAM unknown") + $"   ·   {OptimizeLogic.Size(a.Committed)} committed")).ToArray();
        AutomationProperties.SetName(MemoryPanel, $"Memory by app, {MemorySummary.Text}, {MemoryAdviceBox.Text}");
    }

    private void ShowStartup(((StartupEntry[] Entries, (ChangeRecord Record, bool CanUndo)[] Off, ChangeRecord[] Unsettled, string? Error) Value, string? Error) result)
    {
        var entries = result.Value.Entries ?? [];
        var turnedOff = result.Value.Off ?? [];
        var unsettled = result.Value.Unsettled ?? [];
        bool locked = result.Value.Error != null;
        int on = entries.Count(e => e.State == StartupState.On), off = entries.Count(e => e.State == StartupState.Off), unknown = entries.Length - on - off;
        Put(StartupSummary, result.Error ?? $"{on} on   ·   {off} already off" + (unknown > 0 ? $"   ·   {unknown} unknown" : ""));
        StartupRows.ItemsSource = entries.Where(e => e.State != StartupState.Off).Select(e => new StartupRow(e.Name, $"{e.Source}   ·   {(e.State == StartupState.On ? "On" : "Unknown")}", OptimizeLogic.Advice(e), "Turn off", !locked && OptimizeLogic.CanTurnOff(e) ? e : null)).ToArray();
        UndoRows.ItemsSource = turnedOff.Select(r => new StartupRow(OptimizeLogic.FriendlyName(r.Record.Name), $"Turned off {r.Record.TimeUtc.ToLocalTime():d MMM, HH:mm}", r.CanUndo ? "The app itself is still installed" : "The app has changed. Use Task Manager", "Undo", r.CanUndo ? r.Record : null))
            .Concat(unsettled.Select(r => new StartupRow(OptimizeLogic.FriendlyName(r.Name), $"Interrupted {r.TimeUtc.ToLocalTime():d MMM, HH:mm}", "Something else changed it. Check Task Manager", "Undo", null))).ToArray();
        UndoLabel.Visibility = turnedOff.Length + unsettled.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (result.Value.Error is { } problem) { Put(StartupMessage, problem); StartupMessage.Visibility = Visibility.Visible; }
        AutomationProperties.SetName(StartupPanel, $"Starts with Windows, {StartupSummary.Text}");
    }

    private void ShowOptional((OptionalApp[]? Value, string? Error) result)
    {
        var apps = result.Value ?? [];
        Put(OptionalSummary, result.Error ?? (apps.Length == 0 ? "None of the apps on the list are installed" : $"{apps.Length} installed   ·   Remove only what you don't use"));
        OptionalRows.ItemsSource = apps.Select(a => new ReportRow(a.Name, a.Purpose, "Optional")).ToArray();
        AutomationProperties.SetName(OptionalPanel, $"Optional Windows apps, {OptionalSummary.Text}");
    }
}
