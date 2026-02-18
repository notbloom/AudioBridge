using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Forms;
using System.Drawing;
using AudioBridge.Core;
using AudioBridge.Models;

namespace AudioBridge;

public partial class MainWindow : Window
{
    private readonly AudioCapture _capture = new();
    private readonly AudioAnalyzer _analyzer = new();
    private readonly OscTransmitter _osc = new();
    private NotifyIcon? _trayIcon;
    private bool _running;
    private List<DeviceInfo> _devices = new();
    private DateTime _lastBeatFlash = DateTime.MinValue;
    // Per-frame spike state — refreshed every draw, no flash holdover needed
    // (spikes are shown only on the frame they occur, which is fast enough to see)

    public MainWindow()
    {
        InitializeComponent();
        Topmost = true;
        SetupTray();
        LoadDevices();
        _capture.DataAvailable += OnAudioData;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SpectrumCanvas.SizeChanged += (_, _) => { };
    }

    private void SetupTray()
    {
        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "AudioBridge",
            Visible = true
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show", null, (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); });
        menu.Items.Add("Exit", null, (_, _) => { Cleanup(); System.Windows.Application.Current.Shutdown(); });
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
    }

    private void LoadDevices()
    {
        _devices = AudioCapture.GetAvailableDevices();
        DeviceCombo.ItemsSource = _devices;
        if (_devices.Count > 0)
            DeviceCombo.SelectedIndex = 0;
    }

    private void StartStopBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_running) StartCapture();
        else StopCapture();
    }

    private void StartCapture()
    {
        if (DeviceCombo.SelectedItem is not DeviceInfo device) return;

        if (!int.TryParse(PortBox.Text, out int port)) port = 8000;
        string host = HostBox.Text.Trim();
        if (string.IsNullOrEmpty(host)) host = "127.0.0.1";

        if (!int.TryParse(BandsBox.Text, out int bands) || bands < 1 || bands > 64) bands = 16;
        _analyzer.BandCount = bands;
        _analyzer.BeatThreshold = (float)BeatSlider.Value;
        _analyzer.Gain = (float)GainSlider.Value;
        _analyzer.SpikeSensitivity = (float)PeakSlider.Value;

        _osc.Connect(host, port);
        _capture.Start(device);

        _running = true;
        StartStopBtn.Content = "⏹  Stop";
        StartStopBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x88, 0x22, 0x22));
        StatusLabel.Text = $"  ·  Live → {host}:{port}";
        Dispatcher.Invoke(() => StatusDot.Color = System.Windows.Media.Color.FromRgb(0x44, 0xff, 0x88));
    }

    private void StopCapture()
    {
        _capture.Stop();
        _osc.Disconnect();
        _running = false;
        StartStopBtn.Content = "▶  Start";
        StartStopBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x53, 0x34, 0x83));
        StatusLabel.Text = "  ·  Stopped";
        Dispatcher.Invoke(() => StatusDot.Color = System.Windows.Media.Color.FromRgb(0xff, 0x44, 0x44));
    }

    private void OnAudioData(object? sender, NAudio.Wave.WaveInEventArgs e)
    {
        if (_capture.WaveFormat == null) return;
        var frame = _analyzer.Process(e.Buffer, e.BytesRecorded, _capture.WaveFormat);
        if (frame == null) return;

        _osc.SendFrame(frame);

        Dispatcher.BeginInvoke(() => UpdateVisuals(frame));
    }

    private void UpdateVisuals(AudioFrame frame)
    {
        RmsLabel.Text = $"RMS: {frame.Rms:F3}";
        BpmLabel.Text = frame.Bpm > 0 && _analyzer.BpmInitialized ? $"BPM: {frame.Bpm:F0}" : "BPM: ---";

        if (frame.IsBeat)
        {
            _lastBeatFlash = DateTime.UtcNow;
            BeatLabel2.Text = "● BEAT";
        }
        else if ((DateTime.UtcNow - _lastBeatFlash).TotalMilliseconds > 150)
        {
            BeatLabel2.Text = "";
        }

        // Count spiked bands for footer label
        int spikeCount = 0;
        foreach (var s in frame.SpikedBands)
            if (s) spikeCount++;

        SpikeLabel.Text = spikeCount > 0 ? $"↑ {spikeCount}" : "";

        DrawSpectrum(frame.Bands, frame.SpikedBands);
    }

    private void DrawSpectrum(float[] bands, bool[] spiked)
    {
        SpectrumCanvas.Children.Clear();
        if (bands.Length == 0) return;

        double w = SpectrumCanvas.ActualWidth;
        double h = SpectrumCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        double barWidth = (w / bands.Length) - 1;

        for (int i = 0; i < bands.Length; i++)
        {
            double barH = Math.Max(2, bands[i] * h);
            bool isSpike = i < spiked.Length && spiked[i];

            float t = (float)i / bands.Length;
            byte r, g, b;
            if (isSpike)
            {
                // Bright white-orange for spiked bars
                r = 0xff; g = 0xcc; b = 0x55;
            }
            else
            {
                // Normal purple → cyan gradient
                r = (byte)(83);
                g = (byte)(52 + t * 160);
                b = (byte)(131 + t * 124);
            }

            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(1, barWidth),
                Height = barH,
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b)),
                RadiusX = 2,
                RadiusY = 2
            };
            Canvas.SetLeft(rect, i * (barWidth + 1));
            Canvas.SetBottom(rect, 0);
            SpectrumCanvas.Children.Add(rect);

            // Sharp white cap line on spiked bars to make them pop
            if (isSpike)
            {
                double x0 = i * (barWidth + 1);
                var cap = new Line
                {
                    X1 = x0,
                    Y1 = h - barH,
                    X2 = x0 + Math.Max(1, barWidth),
                    Y2 = h - barH,
                    Stroke = System.Windows.Media.Brushes.White,
                    StrokeThickness = 2
                };
                SpectrumCanvas.Children.Add(cap);
            }
        }
    }

    private void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void BeatSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BeatLabel != null)
            BeatLabel.Text = $"{BeatSlider.Value:F1}";
        _analyzer.BeatThreshold = (float)BeatSlider.Value;
    }

    private void GainSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GainLabel != null)
            GainLabel.Text = $"{GainSlider.Value:F1}";
        _analyzer.Gain = (float)GainSlider.Value;
    }

    private void PeakSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PeakThrLabel != null)
            PeakThrLabel.Text = $"{PeakSlider.Value:F1}";
        _analyzer.SpikeSensitivity = (float)PeakSlider.Value;
    }

    private void AlwaysOnTopCheck_Changed(object sender, RoutedEventArgs e)
    {
        Topmost = AlwaysOnTopCheck.IsChecked == true;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
            Hide();
        base.OnStateChanged(e);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    public void Cleanup()
    {
        StopCapture();
        _capture.Dispose();
        _osc.Dispose();
        _trayIcon?.Dispose();
    }
}
