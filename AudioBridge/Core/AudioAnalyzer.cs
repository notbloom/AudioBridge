using NAudio.Wave;
using NAudio.Dsp;
using AudioBridge.Models;

namespace AudioBridge.Core;

public class AudioAnalyzer
{
    private readonly int _fftSize = 2048;
    private readonly Complex[] _fftBuffer;
    private readonly float[] _window;
    private float[] _pcmBuffer = Array.Empty<float>();
    private int _pcmPos;

    // Band smoothing
    private float[] _smoothedBands = Array.Empty<float>();
    private float _smoothing = 0.8f;

    // Beat detection — low-frequency onset-based
    private readonly Queue<float> _onsetHistory = new();
    private const int OnsetHistoryLength = 86; // ~2 sec of onset values
    private float _prevLowEnergy;
    private float _bpm;
    private bool _bpmInitialized;
    private DateTime _lastBeatTime = DateTime.MinValue;

    // BPM estimation — interval-based with clustering
    private readonly List<double> _beatTimestamps = new();
    private const int MaxBeatTimestamps = 64;
    private const int BpmUpdateEveryNBeats = 4;
    private int _beatsSinceBpmUpdate;

    // Spike detection — independent per-band flux z-score
    private float[] _prevBands = Array.Empty<float>();       // previous frame's raw bands
    private readonly Queue<float[]> _fluxHistory = new();    // rolling per-band flux history
    private const int FluxHistoryLength = 40;                // ~1 sec
    private float _spikeSensitivity = 2.0f;

    public bool BpmInitialized => _bpmInitialized;
    public int BandCount { get; set; } = 16;
    public float BeatThreshold { get; set; } = 1.5f;
    public float Gain { get; set; } = 1.0f;
    public float SpikeSensitivity
    {
        get => _spikeSensitivity;
        set => _spikeSensitivity = Math.Clamp(value, 0.5f, 5.0f);
    }
    public float Smoothing
    {
        get => _smoothing;
        set => _smoothing = Math.Clamp(value, 0f, 0.99f);
    }

    public AudioAnalyzer()
    {
        _fftBuffer = new Complex[_fftSize];
        _window = new float[_fftSize];
        for (int i = 0; i < _fftSize; i++)
            _window[i] = (float)FastFourierTransform.HannWindow(i, _fftSize);
    }

    public AudioFrame? Process(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        var samples = ConvertToMonoFloat(buffer, bytesRecorded, format);
        if (samples.Length == 0) return null;

        if (_pcmBuffer.Length != _fftSize)
        {
            _pcmBuffer = new float[_fftSize];
            _pcmPos = 0;
        }

        AudioFrame? latestFrame = null;
        int sampleIdx = 0;
        while (sampleIdx < samples.Length)
        {
            int toCopy = Math.Min(_fftSize - _pcmPos, samples.Length - sampleIdx);
            Array.Copy(samples, sampleIdx, _pcmBuffer, _pcmPos, toCopy);
            _pcmPos += toCopy;
            sampleIdx += toCopy;

            if (_pcmPos >= _fftSize)
            {
                latestFrame = ProcessWindow(_pcmBuffer, format.SampleRate);
                Array.Copy(_pcmBuffer, _fftSize / 2, _pcmBuffer, 0, _fftSize / 2);
                _pcmPos = _fftSize / 2;
            }
        }

        return latestFrame;
    }

    private AudioFrame ProcessWindow(float[] samples, int sampleRate)
    {
        // FFT
        for (int i = 0; i < _fftSize; i++)
        {
            _fftBuffer[i].X = samples[i] * _window[i];
            _fftBuffer[i].Y = 0;
        }
        FastFourierTransform.FFT(true, (int)Math.Log2(_fftSize), _fftBuffer);

        int specLen = _fftSize / 2;
        float[] spectrum = new float[specLen];
        for (int i = 0; i < specLen; i++)
        {
            float re = _fftBuffer[i].X;
            float im = _fftBuffer[i].Y;
            spectrum[i] = (float)Math.Sqrt(re * re + im * im);
        }

        // Frequency bands
        var bands = ComputeBands(spectrum, sampleRate, BandCount);

        // Smooth bands
        if (_smoothedBands.Length != bands.Length)
            _smoothedBands = new float[bands.Length];
        for (int i = 0; i < bands.Length; i++)
            _smoothedBands[i] = _smoothedBands[i] * _smoothing + bands[i] * (1f - _smoothing);

        // RMS (pre-gain)
        float rms = 0;
        for (int i = 0; i < samples.Length; i++)
            rms += samples[i] * samples[i];
        rms = (float)Math.Sqrt(rms / samples.Length);

        // Apply gain
        float gainedRms = Math.Clamp(rms * Gain, 0f, 1f);
        var gainedBands = new float[_smoothedBands.Length];
        for (int i = 0; i < _smoothedBands.Length; i++)
            gainedBands[i] = Math.Clamp(_smoothedBands[i] * Gain, 0f, 1f);

        // --- Beat detection: low-frequency spectral flux onset ---
        float lowEnergy = ComputeLowFreqEnergy(spectrum, sampleRate);
        float onset = Math.Max(0, lowEnergy - _prevLowEnergy); // half-wave rectified flux
        _prevLowEnergy = lowEnergy;

        bool isBeat = DetectBeat(onset, out float confidence);

        // --- Spike detection: per-band, multiple simultaneous ---
        var spikedBands = DetectSpikes(bands);

        return new AudioFrame
        {
            Bands = gainedBands,
            Spectrum = spectrum,
            Rms = gainedRms,
            IsBeat = isBeat,
            Bpm = _bpm,
            BeatConfidence = confidence,
            SpikedBands = spikedBands
        };
    }

    /// <summary>
    /// Sum energy in the 40-200 Hz range (kick drum / bass region).
    /// </summary>
    private float ComputeLowFreqEnergy(float[] spectrum, int sampleRate)
    {
        float freqPerBin = (sampleRate / 2f) / spectrum.Length;
        int lo = Math.Max(1, (int)(40f / freqPerBin));
        int hi = Math.Min(spectrum.Length - 1, (int)(200f / freqPerBin));

        float sum = 0;
        for (int i = lo; i <= hi; i++)
            sum += spectrum[i] * spectrum[i];
        return sum;
    }

    private bool DetectBeat(float onset, out float confidence)
    {
        confidence = 0;
        _onsetHistory.Enqueue(onset);
        if (_onsetHistory.Count > OnsetHistoryLength)
            _onsetHistory.Dequeue();

        if (_onsetHistory.Count < 20) return false;

        // Compute mean and stddev of onset history
        float mean = 0, mean2 = 0;
        foreach (var o in _onsetHistory)
        {
            mean += o;
            mean2 += o * o;
        }
        mean /= _onsetHistory.Count;
        mean2 /= _onsetHistory.Count;
        float variance = mean2 - mean * mean;
        float stddev = variance > 0 ? (float)Math.Sqrt(variance) : 0.0001f;

        // Dynamic threshold: mean + BeatThreshold * stddev
        float threshold = mean + BeatThreshold * stddev;

        if (threshold < 0.00001f) return false; // silence guard

        confidence = Math.Clamp((onset - mean) / (BeatThreshold * stddev), 0f, 1f);

        if (onset > threshold)
        {
            var now = DateTime.UtcNow;
            // Debounce: min interval based on max-BPM (250 => 240ms)
            if ((now - _lastBeatTime).TotalMilliseconds > 240)
            {
                DateTime prevBeatTime = _lastBeatTime;
                _lastBeatTime = now;
                UpdateBpm(prevBeatTime);
                return true;
            }
        }
        return false;
    }

    private void UpdateBpm(DateTime prevBeatTime)
    {
        if (prevBeatTime == DateTime.MinValue) return;

        double now = _lastBeatTime.Ticks / (double)TimeSpan.TicksPerSecond;
        _beatTimestamps.Add(now);
        if (_beatTimestamps.Count > MaxBeatTimestamps)
            _beatTimestamps.RemoveAt(0);

        _beatsSinceBpmUpdate++;
        if (_beatsSinceBpmUpdate < BpmUpdateEveryNBeats && _bpmInitialized)
            return;
        _beatsSinceBpmUpdate = 0;

        if (_beatTimestamps.Count < 4) return;

        // Compute all inter-beat intervals
        var intervals = new List<double>();
        for (int i = 1; i < _beatTimestamps.Count; i++)
        {
            double iv = _beatTimestamps[i] - _beatTimestamps[i - 1];
            if (iv > 0.24 && iv < 2.0) // 30-250 BPM range
                intervals.Add(iv);
        }

        if (intervals.Count < 3) return;

        // Cluster intervals: find the most common interval via histogram
        // Bin width: 20ms
        const double binWidth = 0.020;
        var bins = new Dictionary<int, List<double>>();
        foreach (var iv in intervals)
        {
            int bin = (int)(iv / binWidth);
            if (!bins.ContainsKey(bin))
                bins[bin] = new List<double>();
            bins[bin].Add(iv);
        }

        // Find the bin (and neighbors) with the most intervals
        int bestBin = 0;
        int bestCount = 0;
        foreach (var kvp in bins)
        {
            // Count this bin + adjacent bins
            int count = kvp.Value.Count;
            if (bins.TryGetValue(kvp.Key - 1, out var prev)) count += prev.Count;
            if (bins.TryGetValue(kvp.Key + 1, out var next)) count += next.Count;
            if (count > bestCount)
            {
                bestCount = count;
                bestBin = kvp.Key;
            }
        }

        // Average the intervals in the winning cluster (bin +/- 1)
        double sum = 0;
        int n = 0;
        for (int b = bestBin - 1; b <= bestBin + 1; b++)
        {
            if (bins.TryGetValue(b, out var list))
            {
                foreach (var iv in list)
                {
                    sum += iv;
                    n++;
                }
            }
        }

        if (n < 2) return;

        double avgInterval = sum / n;
        float candidateBpm = (float)(60.0 / avgInterval);

        // Octave correction: if we're roughly double the previous BPM, halve it
        // (common issue: detecting every 8th note instead of every beat)
        if (_bpmInitialized && _bpm > 0)
        {
            float ratio = candidateBpm / _bpm;
            if (ratio > 1.8f && ratio < 2.2f)
                candidateBpm /= 2f;
            else if (ratio > 0.45f && ratio < 0.55f)
                candidateBpm *= 2f;
        }

        candidateBpm = Math.Clamp(candidateBpm, 40f, 250f);

        // Smooth BPM transitions
        if (_bpmInitialized)
            _bpm = _bpm * 0.7f + candidateBpm * 0.3f;
        else
            _bpm = candidateBpm;

        _bpmInitialized = true;
    }

    /// <summary>
    /// Per-band spike detector. Returns a bool[] the same length as rawBands.
    /// Each entry is true if that specific band spiked this frame.
    /// Multiple bands can fire simultaneously — each is evaluated independently.
    /// Uses half-wave rectified spectral flux z-score so quiet bands spike as
    /// readily as loud ones.
    /// </summary>
    private bool[] DetectSpikes(float[] rawBands)
    {
        int numBands = rawBands.Length;
        var spiked = new bool[numBands];

        // Seed on first call or band-count change
        if (_prevBands.Length != numBands)
        {
            _prevBands = (float[])rawBands.Clone();
            return spiked;
        }

        // Half-wave rectified flux: only positive jumps count
        var flux = new float[numBands];
        for (int b = 0; b < numBands; b++)
            flux[b] = Math.Max(0f, rawBands[b] - _prevBands[b]);

        _fluxHistory.Enqueue(flux);
        if (_fluxHistory.Count > FluxHistoryLength)
            _fluxHistory.Dequeue();

        Array.Copy(rawBands, _prevBands, numBands);

        if (_fluxHistory.Count < 8) return spiked;

        // Evaluate every band independently
        for (int b = 0; b < numBands; b++)
        {
            float mean = 0f, mean2 = 0f;
            foreach (var h in _fluxHistory)
            {
                float v = b < h.Length ? h[b] : 0f;
                mean  += v;
                mean2 += v * v;
            }
            mean  /= _fluxHistory.Count;
            mean2 /= _fluxHistory.Count;
            float variance = mean2 - mean * mean;
            float stddev   = variance > 0f ? (float)Math.Sqrt(variance) : 1e-6f;

            float zScore = (flux[b] - mean) / stddev;
            spiked[b] = zScore >= _spikeSensitivity;
        }

        return spiked;
    }

    private float[] ComputeBands(float[] spectrum, int sampleRate, int bandCount)
    {
        float nyquist = sampleRate / 2f;
        float freqPerBin = nyquist / spectrum.Length;
        float minFreq = 20f;
        float maxFreq = Math.Min(20000f, nyquist);

        float logMin = (float)Math.Log10(minFreq);
        float logMax = (float)Math.Log10(maxFreq);
        float logStep = (logMax - logMin) / bandCount;

        var bands = new float[bandCount];
        for (int b = 0; b < bandCount; b++)
        {
            float bandStart = (float)Math.Pow(10, logMin + b * logStep);
            float bandEnd = (float)Math.Pow(10, logMin + (b + 1) * logStep);

            int binStart = Math.Max(0, (int)(bandStart / freqPerBin));
            int binEnd = Math.Min(spectrum.Length - 1, (int)(bandEnd / freqPerBin));

            float sum = 0;
            int count = 0;
            for (int i = binStart; i <= binEnd; i++)
            {
                sum += spectrum[i];
                count++;
            }
            bands[b] = count > 0 ? sum / count : 0f;
            bands[b] = Math.Min(1f, bands[b] * 10f); // normalize
        }
        return bands;
    }

    private static float[] ConvertToMonoFloat(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        int bytesPerSample = format.BitsPerSample / 8;
        int channels = format.Channels;
        int sampleCount = bytesRecorded / (bytesPerSample * channels);
        var samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float sum = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int offset = (i * channels + ch) * bytesPerSample;
                if (offset + bytesPerSample > buffer.Length) continue;

                float s = 0;
                if (format.Encoding == WaveFormatEncoding.IeeeFloat)
                {
                    s = BitConverter.ToSingle(buffer, offset);
                }
                else if (bytesPerSample == 2)
                {
                    s = BitConverter.ToInt16(buffer, offset) / 32768f;
                }
                else if (bytesPerSample == 3)
                {
                    int val = buffer[offset] | (buffer[offset + 1] << 8) | ((sbyte)buffer[offset + 2] << 16);
                    s = val / 8388608f;
                }
                else if (bytesPerSample == 4)
                {
                    s = BitConverter.ToInt32(buffer, offset) / 2147483648f;
                }
                sum += s;
            }
            samples[i] = sum / channels;
        }
        return samples;
    }
}
