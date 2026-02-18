namespace AudioBridge.Models;

public class AppSettings
{
    public string OscHost { get; set; } = "127.0.0.1";
    public int OscPort { get; set; } = 8000;
    public int BandCount { get; set; } = 16;
    public float BeatThreshold { get; set; } = 1.5f;
    public string SelectedDeviceId { get; set; } = "";
    public bool UseLoopback { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public float Smoothing { get; set; } = 0.8f;
}
