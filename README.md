# AudioBridge - C# .NET 8 WPF Audio to OSC Bridge

A Windows-native WPF application that captures audio from WASAPI loopback (system audio) or microphone input, analyzes it in real-time using FFT, detects beats, and transmits the data via OSC (UDP) to Unreal Engine 5 or other applications.

## Features

- **Audio Capture**: WASAPI loopback for system audio + microphone input support
- **Real-time FFT Analysis**: 2048-point FFT with Hann windowing
- **Logarithmic Frequency Bands**: Configurable 1-64 frequency bands for music-reactive visuals
- **Beat Detection**: Automatic BPM tracking with confidence scoring
- **OSC Transmission**: Sends frequency bands, RMS, beat detection, and BPM via UDP
- **Live Visualization**: Real-time spectrum analyzer with color-coded bars
- **System Tray**: Minimize to system tray, always-on-top window option
- **Smooth Filtering**: Adjustable exponential smoothing for stable visuals

## System Requirements

- **OS**: Windows 10/11 (WASAPI support)
- **.NET Runtime**: .NET 8.0 Desktop Runtime
- **Audio Device**: Active audio output (for loopback) or microphone

## Building

### Prerequisites
- Visual Studio 2022 with .NET 8.0 SDK installed, OR
- .NET 8.0 SDK from https://dotnet.microsoft.com/download

### Build Steps

```bash
cd AudioBridge
dotnet restore
dotnet build --configuration Release
```

### Output
Built executable: `AudioBridge\bin\Release\net8.0-windows\AudioBridge.exe`

## Usage

### Running the Application

1. **Launch AudioBridge.exe** on Windows
2. **Select Audio Source**: 
   - "System Audio (Loopback)" - captures everything playing on your speakers
   - "Microphone" - captures mic input
   - Other available capture devices
3. **Configure OSC Target**:
   - Host: IP address of OSC receiver (default: 127.0.0.1 for localhost)
   - Port: OSC port number (default: 8000)
4. **Adjust Settings**:
   - **Bands**: Number of frequency bands (16 recommended, 1-64 range)
   - **Beat Sens** (Sensitivity): Detection threshold (1.1 = very sensitive, 3.0 = less sensitive)
5. **Click "▶ Start"** to begin capture and transmission
6. Status indicator shows "Live → [host:port]" when active

### Unreal Engine 5 Integration

#### Setup OSC Listener in UE5

1. In your UE5 project, install the OSC plugin (usually built-in)
2. Enable the OSC plugin in your project settings
3. Create a blueprint that listens to OSC messages on port 8000:

```
Blueprint: OscDispatcher/Listener
Listen on port 8000
Handle messages:
  - /audio/bands (float array) → frequency data
  - /audio/rms (float) → overall energy
  - /audio/beat (int) → beat trigger (value = 1)
  - /audio/bpm (float) → beats per minute
  - /audio/beatconfidence (float) → beat confidence 0.0-1.0
```

#### Example UE5 Blueprint Node Chain
```
OSC Receiver → Parse Float Array from /audio/bands
           → Parse Float from /audio/rms
           → Parse Int from /audio/beat
           → Material Parameter Updates
           → Particle System Spawning
           → Animation Playback (synchronized to BPM)
```

## OSC Message Format

AudioBridge sends the following messages at ~43 Hz (typical audio buffer rate):

| Address | Type | Description |
|---------|------|-------------|
| `/audio/bands` | float array | Frequency band values (0.0-1.0) |
| `/audio/rms` | float | Root Mean Square energy (0.0-1.0) |
| `/audio/beat` | int | 1 when beat detected, 0 otherwise |
| `/audio/bpm` | float | Estimated BPM (40-250) |
| `/audio/beatconfidence` | float | Beat detection confidence (0.0-1.0) |

### Example OSC Packet (Hex)
```
2f 61 75 64 69 6f 2f 62 61 6e 64 73 00 00 2c 66   /audio/bands..,f
66 66 66 00 3d cc cc cd 3e 4c cc cd 3e 99 99 9a   fff.=...>L......
[followed by 16 floats in big-endian format]
```

## Configuration

### Settings Available in UI

- **Audio Source**: Dropdown to select capture device
- **OSC Host**: Target IP (supports local/remote networks)
- **OSC Port**: Target UDP port
- **Bands**: 1-64 frequency bands (higher = more detail, more CPU)
- **Beat Sensitivity**: 1.1 (very sensitive) to 3.0 (less sensitive)
- **Always on Top**: Keep window above other windows
- **Smooth Fade**: Beat indicator fades after 150ms

### Advanced Settings (Code)

In `AudioAnalyzer.cs`, adjust these constants:
```csharp
private readonly int _fftSize = 2048;              // FFT window size (512/1024/2048/4096)
private const int EnergyHistoryLength = 43;        // Beat detection history length (ms)
private float _smoothing = 0.8f;                   // Band smoothing (0.0-0.99)
private const int BpmSmoothingSamples = 8;         // BPM calculation averaging
```

## Architecture

### Core Components

1. **AudioCapture.cs** - WASAPI wrapper, device enumeration
2. **AudioAnalyzer.cs** - FFT processing, beat detection, band computation
3. **OscTransmitter.cs** - Manual OSC packet building, UDP transmission
4. **MainWindow** (XAML + C#) - WPF UI with visualization

### Data Flow
```
[Windows Audio Device]
        ↓
[WASAPI Capture]
        ↓
[Audio Buffer (WaveInEventArgs)]
        ↓
[AudioAnalyzer.Process()]
    ├→ ConvertToMonoFloat()
    ├→ FFT Analysis
    ├→ Frequency Binning (Log Scale)
    ├→ Exponential Smoothing
    ├→ Beat Detection (Energy Ratio)
    └→ AudioFrame (bands[], rms, isBeat, bpm)
        ↓
[OscTransmitter.SendFrame()]
    └→ UDP/OSC → Network → UE5 / Max/MSP / etc.
        ↓
[MainWindow Visualization]
    └→ Real-time Spectrum Bars + Stats
```

## Troubleshooting

### No Audio Input
- Ensure your audio device is set as default in Windows
- WASAPI Loopback requires audio output to be active
- Run as Administrator if device access is denied

### OSC Messages Not Received in UE5
- Check firewall: UDP port 8000 must be open
- Verify OSC Target IP is correct (use `ipconfig` to find your IP)
- Check UE5's OSC listener is enabled on the same port
- Use Wireshark to verify UDP packets are being sent

### High CPU Usage
- Reduce number of bands (use 8 or 16 instead of 64)
- Increase beat detection threshold (sensitivity slider)
- Lower FFT window size (modify in AudioAnalyzer.cs)

### Beat Detection Not Triggering
- Increase sensitivity (move slider left toward 1.1)
- Ensure audio input is loud enough (check RMS display)
- Audio source may not have clear transients (try different content)

## Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| NAudio | 2.2.1 | WASAPI audio capture, FFT, format conversion |
| Hardcodet.NotifyIcon.Wpf | 1.1.0 | System tray icon integration |
| OscCore | 1.0.5 | OSC message utilities (optional, using manual UDP) |

## Notes for Developers

- **Thread Safety**: Audio callback runs on WASAPI thread, UI updates marshaled via Dispatcher
- **Memory**: 2048 samples + FFT buffer + history queues ≈ 200 KB per analyzer
- **Latency**: WASAPI buffers typically 10-40ms; additional analysis ~5-10ms
- **OSC Compatibility**: Tested with Max/MSP, Pure Data, Unreal Engine 5.4+

## License & Attribution

Built with C# .NET 8, NAudio library, and WPF.
Designed for Unreal Engine 5 audio-reactive applications.

## Future Enhancements

- [ ] Custom frequency band editor
- [ ] Beat detection history/waveform view
- [ ] Multiple OSC outputs (broadcast mode)
- [ ] MIDI output support
- [ ] Configuration persistence (JSON)
- [ ] GPU-accelerated FFT (if performance needed)

---

**AudioBridge v1.0** - Ready for production audio-reactive systems
