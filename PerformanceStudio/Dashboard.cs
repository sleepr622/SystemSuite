using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PerformanceStudio;

public partial class MainWindow
{
    private bool _dark, _bits, _binding;
    private string[] _names = [];
    private readonly TextBlock[,] _cells = new TextBlock[5,3];

    private void Prepare()
    {
        for (int i=0;i<5;i++)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            for (int j=0;j<3;j++)
            {
                var text = new TextBlock { TextAlignment = j==0 ? TextAlignment.Left : TextAlignment.Right,
                    FontSize=13, FontWeight=j==2 ? FontWeights.SemiBold : FontWeights.Normal };
                if (j==1) text.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
                Grid.SetColumn(text,j);
                grid.Children.Add(text);
                _cells[i,j] = text;
            }
            Rows.Children.Add(grid);
        }
        BindOptions([]);
        RefreshButton.Click += (_,_) => ScanIfOpen();
    }

    private void ChangeTheme(object sender, RoutedEventArgs e)
    {
        _dark = !_dark;
        void Set(string key, string light, string dark)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? dark : light));
            brush.Freeze();
            Resources[key] = brush;
        }
        Set("CanvasColor","#F2F5FA","#101826");
        Set("Paper","#FFFFFF","#1A2639");
        Set("Ink","#14243D","#F0F5FF");
        Set("Sub","#50647E","#B3C3DB");
        Set("Line","#DAE3EE","#354761");
        Set("CPU","#2563EB","#81B4FF");
        Set("RAM","#008578","#55DCC3");
        Set("SSD","#8453CF","#C4A3FF");
        Theme.Content = _dark ? "Light mode" : "Dark mode";
    }

    private void BindOptions(string[] available)
    {
        if (Interfaces.IsDropDownOpen) return;
        var pin = _sampler.Requested;
        var names = available;
        if (!string.IsNullOrWhiteSpace(pin) && !names.Contains(pin,StringComparer.OrdinalIgnoreCase))
            names = [.. names, pin];
        if (Interfaces.Items.Count > 0 && names.SequenceEqual(_names)) return;
        _binding = true;
        try
        {
            _names = names;
            Interfaces.ItemsSource = new[] { "Auto" }.Concat(names).ToArray();
            Interfaces.SelectedIndex = 1+Array.FindIndex(names,n=>string.Equals(n,pin,StringComparison.OrdinalIgnoreCase));
        }
        finally { _binding = false; }
    }

    private void PickAdapter(object sender, SelectionChangedEventArgs e)
    {
        if (_binding || !_started || Interfaces.SelectedIndex < 0) return;
        _sampler.Requested = Interfaces.SelectedIndex==0 ? null : _names[Interfaces.SelectedIndex-1];
        var card = _cards[4];
        card.LastSuccess = null;
        card.Latest = null;
        card.Remaining = 0;
        card.LastCompletion = System.Diagnostics.Stopwatch.GetTimestamp();
        Render(card,false);
        if (!card.Busy) Begin(card);
    }

    private void ChangeUnits(object sender, RoutedEventArgs e)
    {
        _bits = !_bits;
        Units.Content = _bits ? "Mbps" : "Bytes/s";
        Render(_cards[4],_cards[4].Stale);
    }

    private static void Put(TextBlock target,string text)
    {
        if (target.Text!=text) target.Text=text;
    }

    private void Render(Card card,bool stale)
    {
        card.Stale = stale;
        if (_minimized) return;
        var m = card.Latest;
        string state = stale ? "Stale" : m?.State ?? "Collecting";
        bool ok = state=="Ready";
        string detail = stale ? "Waiting for fresh data" : m?.Detail ?? "Collecting…";
        string stamp = card.LastSuccess?.ToString("HH:mm:ss") ?? "—";
        string status = ok ? stamp : state;
        if (card.Box==GpuBox) { Put(GpuBox,status); Put(GpuDetail,detail); AutomationProperties.SetName(GpuCard,$"GPU engines, {status}, {detail}"); return; }
        if (card.Box==TempBox)
        {
            Put(TempBox,status);
            Put(TempDetail,detail);
            AutomationProperties.SetName(TempCard,$"Temperature, {status}, {detail}");
            return;
        }
        if (card.Box==OwnBox)
        {
            Put(OwnBox,ok ? detail : "Studio overhead · " + state);
            return;
        }
        Put(card.Box,status);
        card.Box.ToolTip = $"Last success {stamp} · {detail}";
        if (card.Box==ProcessBox)
        {
            var items = ok ? m?.Rows : null;
            for (int i=0;i<5;i++)
            {
                var row = items!=null && i<items.Length ? items[i] : default;
                Put(_cells[i,0],row.Name ?? "");
                Put(_cells[i,1],row.Name==null ? "" : row.Id.ToString());
                Put(_cells[i,2],row.Name==null ? "" : $"{row.Bytes/1048576d:N1} MiB");
            }
            Put(ProcessHint,ok ? $"Top 5 by working set   ·   {detail}" : detail);
            return;
        }
        if (card.Box==AdapterBox)
        {
            if (m?.Options is {} names) BindOptions(names);
            var t = ok ? m?.Network : null;
            Put(Down,t==null ? "—" : Readings.Rate(t.Down,_bits));
            Put(Up,t==null ? "—" : Readings.Rate(t.Up,_bits));
            Put(AdapterHint,t==null ? detail : $"{(_sampler.Requested==null?"Auto":"Selected")}   ·   {t.Name}");
            AdapterHint.ToolTip=AdapterHint.Text;
            return;
        }
        var (value,description,meter,container,label) = card.Box==CpuBox
            ? (CpuValue,CpuDetail,CpuMeter,CpuCard,"Processor")
            : card.Box==MemoryBox ? (MemoryValue,MemoryDetail,MemoryMeter,MemoryCard,"Memory")
            : (DiskValue,DiskDetail,DiskMeter,DiskCard,"System drive");
        double? percent = ok ? m?.Percent : null;
        Put(value,percent.HasValue ? $"{percent:F1}%" : "—");
        Put(description,detail);
        description.ToolTip=detail;
        meter.Add(percent);
        AutomationProperties.SetName(container,$"{label}, {state}, {value.Text}, {detail}");
    }
}
