using System.Windows;
using System.Windows.Automation;

namespace PerformanceStudio;

internal sealed record ReportRow(string Name, string Detail, string Value)
{
    public override string ToString() => $"{Name}, {Detail}, {Value}";
}

// Report-only page. It scans when opened or refreshed, never on a timer, and has no action that changes Windows.
public partial class MainWindow
{
    private bool _optimize, _scanning;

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
        if (!_optimize || _scanning) return;
        _scanning = true;
        Put(ScanBox, "Scanning…");
        try
        {
            var memory = Task.Run(() => Try(() => (OptimizeReader.Totals(), OptimizeReader.Apps(8))));
            var startup = Task.Run(() => Try(OptimizeReader.Startup));
            var optional = Task.Run(() => Try(OptimizeReader.OptionalApps));
            await Task.WhenAll(memory, startup, optional);
            if (_stop.IsCancellationRequested) return;
            ShowMemory(await memory);
            ShowStartup(await startup);
            ShowOptional(await optional);
            Put(ScanBox, $"Scanned {DateTime.Now:HH:mm:ss}   ·   Refresh to scan again");
        }
        finally { _scanning = false; }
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
        MemoryRows.ItemsSource = error != null ? null : value.Apps.Select(a => new ReportRow(a.Name, a.Count == 1 ? "1 process" : $"{a.Count} processes", OptimizeLogic.Size(a.Bytes))).ToArray();
        AutomationProperties.SetName(MemoryPanel, $"Memory by app, {MemorySummary.Text}, {MemoryAdviceBox.Text}");
    }

    private void ShowStartup((StartupEntry[]? Value, string? Error) result)
    {
        var entries = result.Value ?? [];
        int on = entries.Count(e => e.State == StartupState.On), off = entries.Count(e => e.State == StartupState.Off), unknown = entries.Length - on - off;
        Put(StartupSummary, result.Error ?? $"{on} on   ·   {off} already off" + (unknown > 0 ? $"   ·   {unknown} unknown" : ""));
        StartupRows.ItemsSource = entries.Where(e => e.State != StartupState.Off).Select(e => new ReportRow(e.Name, $"{e.Source}   ·   {(e.State == StartupState.On ? "On" : "Unknown")}", OptimizeLogic.Advice(e))).ToArray();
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
