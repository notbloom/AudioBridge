using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace AudioBridge.Core;

public class DeviceInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsLoopback { get; set; }
}

public class AudioCapture : IDisposable
{
    private IWaveIn? _capture;
    private readonly object _lock = new();
    private bool _disposed;

    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public WaveFormat? WaveFormat => _capture?.WaveFormat;
    public bool IsCapturing { get; private set; }

    public static List<DeviceInfo> GetAvailableDevices()
    {
        var devices = new List<DeviceInfo>();

        // Add loopback option
        devices.Add(new DeviceInfo
        {
            Id = "loopback_default",
            Name = "🔊 System Audio (Loopback)",
            IsLoopback = true
        });

        // Add capture devices (microphones, etc.)
        var enumerator = new MMDeviceEnumerator();
        var captureDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        foreach (var dev in captureDevices)
        {
            devices.Add(new DeviceInfo
            {
                Id = dev.ID,
                Name = $"🎤 {dev.FriendlyName}",
                IsLoopback = false
            });
        }

        // Also add render devices as loopback sources
        var renderDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        foreach (var dev in renderDevices)
        {
            if (dev.ID == enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)?.ID)
                continue; // already covered by default loopback
            devices.Add(new DeviceInfo
            {
                Id = $"loopback_{dev.ID}",
                Name = $"🔊 {dev.FriendlyName} (Loopback)",
                IsLoopback = true
            });
        }

        return devices;
    }

    public void Start(DeviceInfo device)
    {
        lock (_lock)
        {
            Stop();

            if (device.IsLoopback)
            {
                if (device.Id == "loopback_default")
                {
                    _capture = new WasapiLoopbackCapture();
                }
                else
                {
                    var deviceId = device.Id.Replace("loopback_", "");
                    var enumerator = new MMDeviceEnumerator();
                    var mmDevice = enumerator.GetDevice(deviceId);
                    _capture = new WasapiLoopbackCapture(mmDevice);
                }
            }
            else
            {
                var enumerator = new MMDeviceEnumerator();
                var mmDevice = enumerator.GetDevice(device.Id);
                _capture = new WasapiCapture(mmDevice);
            }

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
            IsCapturing = true;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_capture != null)
            {
                _capture.StopRecording();
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.Dispose();
                _capture = null;
            }
            IsCapturing = false;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        DataAvailable?.Invoke(this, e);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        IsCapturing = false;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Stop();
            _disposed = true;
        }
    }
}
