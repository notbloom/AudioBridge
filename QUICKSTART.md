# AudioBridge Quick Start Guide

## 1. Build on Windows

```bash
# Navigate to project folder
cd AudioBridge

# Restore NuGet packages
dotnet restore

# Build Release version
dotnet build --configuration Release

# Or use Visual Studio 2022
# File → Open → AudioBridge\AudioBridge.csproj
# Build → Build Solution
```

## 2. Run the Application

```bash
# Option A: Command line
AudioBridge\bin\Release\net8.0-windows\AudioBridge.exe

# Option B: From Visual Studio
Press F5 or Debug → Start Debugging
```

## 3. Quick Configuration

1. **Audio Source**: Select "System Audio (Loopback)" or your microphone
2. **OSC Target**: Leave as 127.0.0.1:8000 for local testing
3. **Bands**: Default 16 is good for most uses
4. **Beat Sensitivity**: Start at 1.5, adjust as needed
5. **Click "▶ Start"** → Green indicator shows "Live"

## 4. Test with UE5

### In Unreal Engine 5:

1. Enable OSC Plugin:
   - Edit → Plugins → Search "OSC" → Enable

2. In your Blueprint:
   - Create OSC Dispatcher actor
   - Set listen port to 8000
   - Bind to `/audio/bands` message
   - Print first band value to verify

3. Sample Blueprint Node:
   ```
   Event Tick
   └─ Get OSC Dispatcher
      └─ Get Received OSC Bundles
         └─ Break OSC Bundle (for each)
            └─ Get OSC Message Element
               └─ Parse as Float Array
                  └─ Use array values for effects
   ```

## 5. Verify Communication

### Using Python (OSC Monitor)

```python
from pythonosc import dispatcher, osc_server
import argparse

def handler(addr, *args):
    print(f"{addr}: {args}")

dispatcher = dispatcher.Dispatcher()
dispatcher.map("/audio/*", handler)
server = osc_server.ThreadingOSCUDPServer(("127.0.0.1", 8000), dispatcher)
server.serve_forever()
```

Run this on the same machine, AudioBridge will send messages and you'll see them printed.

### Using Wireshark

1. Install Wireshark
2. Start capture on your network interface
3. Filter: `udp.port == 8000`
4. Start AudioBridge and look for UDP packets
5. Each packet contains OSC messages from AudioBridge

## 6. Common Settings

### For Music Visualization
- Bands: 16-32
- Beat Sensitivity: 1.3-1.5
- Audio: System Audio (Loopback)

### For Microphone Input
- Bands: 8-16
- Beat Sensitivity: 1.2 (more lenient)
- Gain: Microphone might need boost in Windows audio settings

### For Gaming/VR
- Bands: 32 (high detail)
- Beat Sensitivity: 1.5
- OSC Remote Host: Target machine IP

## 7. Troubleshooting Quick Fixes

| Issue | Fix |
|-------|-----|
| No audio capture | Run as Administrator, check audio device default |
| No OSC received | Verify Windows Firewall allows UDP:8000, check IP |
| High CPU | Reduce bands to 8, increase beat sensitivity |
| Crashes | Update .NET 8.0 Desktop Runtime from microsoft.com |

## 8. Next Steps

- Modify frequency bands in code for different frequency ranges
- Add custom OSC messages in OscTransmitter.cs
- Create material animations triggered by `/audio/beat`
- Use BPM data to sync particle systems or music

---

**Need help?** Check README.md for detailed architecture and troubleshooting.
