using System;

using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PerformanceStudio;

public partial class MainWindow : Window
{
    // Scheduling and display state live on the dispatcher. Only the reads run on workers.
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource _stop = new();
    private readonly WindowsSampler _sampler = new();
    private readonly Card[] _cards;
    private bool _started;
    private bool _minimized;

    private sealed class Card(TextBlock box, int seconds, Func<Metric> read)
    {
        public readonly TextBlock Box = box;
        public readonly int Seconds = seconds;
        public readonly Func<Metric> Read = read;
        public bool Stale;
        public int Remaining;
        public bool Busy;
        public long LastCompletion = Stopwatch.GetTimestamp();
        public Metric? Latest;
        public DateTime? LastSuccess;
        public bool DelayNext;
    }

    public MainWindow()
    {
        InitializeComponent();
        var version = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(typeof(MainWindow).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
        if (!string.IsNullOrWhiteSpace(version?.InformationalVersion)) Subtitle.Text = $"Local monitoring   /   Read-only   /   v{version.InformationalVersion}";
        Prepare();
        var sampler = _sampler;
        _cards =
        [
            new Card(CpuBox, 1, sampler.Cpu),
            new Card(MemoryBox, 2, sampler.Memory),
            new Card(DiskBox, 30, sampler.Disk),
            new Card(ProcessBox, 5, sampler.Processes),
            new Card(AdapterBox, 2, sampler.Adapter),
            new Card(OwnBox, 5, sampler.Overhead),
            new Card(TempBox, 2, sampler.Thermals),
            new Card(GpuBox, 2, sampler.Gpu)
        ];
        // Process-local test hook delays only the second RAM request, once.
        _cards[1].DelayNext = Environment.GetEnvironmentVariable("PERFORMANCE_STUDIO_TEST_DELAY_RAM") == "1";
        _clock.Tick += (_, _) => Pulse(false);
        Loaded += (_, _) =>
        {
            if (_started) return;
            _started = true;
            _minimized = WindowState == WindowState.Minimized;
            _clock.Start();
            Pulse(true);
        };
        StateChanged += (_, _) =>
        {
            bool previous = _minimized;
            _minimized = WindowState == WindowState.Minimized;
            if (!_started || previous == _minimized) return;
            if (_minimized)
            {
                foreach (var card in _cards) card.Remaining = Period(card);
            }
            else Pulse(true);
        };
        Closed += (_, _) => { _clock.Stop(); _stop.Cancel(); _ = Task.Run(_sampler.CloseGpu); };
    }

    private int Period(Card card) => _minimized ? Math.Max(15, card.Seconds) : card.Seconds;

    private void Refresh_Click(object sender, RoutedEventArgs e) => Pulse(true);

    private void Pulse(bool force)
    {
        if (!_started || _stop.IsCancellationRequested) return;
        foreach (var card in _cards)
        {
            if (force) card.Remaining = 0;
            else if (card.Remaining > 0) card.Remaining--;
            if (card.Remaining == 0 && !card.Busy) Begin(card);
            if (!card.Stale && Stopwatch.GetElapsedTime(card.LastCompletion).TotalSeconds >= 2 * Period(card))
                Render(card, stale: true);
        }
    }

    private void Begin(Card card)
    {
        card.Busy = true;
        card.Remaining = Period(card);
        _ = UpdateAsync(card, _stop.Token);
    }

    private async Task UpdateAsync(Card card, CancellationToken token)
    {
        try
        {
            if (card.DelayNext && card.Latest != null)
            {
                card.DelayNext = false;
                await Task.Delay(TimeSpan.FromSeconds(10), token);
            }
            var metric = await Task.Run(card.Read, token);
            if (token.IsCancellationRequested) return;
            if (card.Box == AdapterBox && metric.Request != _sampler.Requested)
            {
                card.Remaining = 0;
                return;
            }
            card.LastCompletion = Stopwatch.GetTimestamp();
            card.Latest = metric;
            if (metric.State == "Ready") card.LastSuccess = metric.Time;

            Render(card, stale: false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                card.Box.Text = $"Unavailable\n{ex.GetType().Name}\nRetrying automatically";
        }
        finally { card.Busy = false; }
    }

}
