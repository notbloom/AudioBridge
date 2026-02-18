namespace AudioBridge.Models;

public class AudioFrame
{
    public float[] Bands { get; set; } = Array.Empty<float>();
    public float[] Spectrum { get; set; } = Array.Empty<float>();
    public float Rms { get; set; }
    public bool IsBeat { get; set; }
    public float Bpm { get; set; }
    public float BeatConfidence { get; set; }
    /// <summary>
    /// One entry per band. True if that band spiked this frame.
    /// Multiple bands can spike simultaneously.
    /// </summary>
    public bool[] SpikedBands { get; set; } = Array.Empty<bool>();
}
