using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AudioBridge.Models;

namespace AudioBridge.Core;

public class OscTransmitter : IDisposable
{
    private UdpClient? _udpClient;
    private IPEndPoint? _endpoint;
    private bool _disposed;
    private readonly object _lock = new();

    public string Host { get; private set; } = "127.0.0.1";
    public int Port { get; private set; } = 8000;
    public bool IsConnected { get; private set; }

    public void Connect(string host, int port)
    {
        lock (_lock)
        {
            Disconnect();
            Host = host;
            Port = port;
            _udpClient = new UdpClient();
            _endpoint = new IPEndPoint(IPAddress.Parse(host), port);
            IsConnected = true;
        }
    }

    public void Disconnect()
    {
        lock (_lock)
        {
            _udpClient?.Close();
            _udpClient?.Dispose();
            _udpClient = null;
            IsConnected = false;
        }
    }

    public void SendFrame(AudioFrame frame)
    {
        if (!IsConnected || _udpClient == null || _endpoint == null) return;

        try
        {
            // Send bands array: /audio/bands ,f[N]
            SendFloatArray("/audio/bands", frame.Bands);

            // Send RMS: /audio/rms ,f
            SendFloat("/audio/rms", frame.Rms);

            // Send beat: /audio/beat ,i 1
            if (frame.IsBeat)
                SendInt("/audio/beat", 1);

            // Send BPM: /audio/bpm ,f
            SendFloat("/audio/bpm", frame.Bpm);

            // Send beat confidence: /audio/beatconfidence ,f
            SendFloat("/audio/beatconfidence", frame.BeatConfidence);

            // Send spikes: /audio/spikes ,f[N]  — 1.0 per spiked band, 0.0 otherwise
            if (frame.SpikedBands.Length > 0)
            {
                var spikeFloats = new float[frame.SpikedBands.Length];
                for (int i = 0; i < frame.SpikedBands.Length; i++)
                    spikeFloats[i] = frame.SpikedBands[i] ? 1f : 0f;
                SendFloatArray("/audio/spikes", spikeFloats);
            }
        }
        catch (Exception)
        {
            // Silently ignore send errors (UE might not be running)
        }
    }

    private void SendFloatArray(string address, float[] values)
    {
        // OSC message: address string + type tag string + data
        var addrBytes = OscString(address);
        var typeTag = "," + new string('f', values.Length);
        var typeBytes = OscString(typeTag);

        using var ms = new MemoryStream();
        ms.Write(addrBytes);
        ms.Write(typeBytes);
        foreach (var v in values)
        {
            var bytes = BitConverter.GetBytes(v);
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            ms.Write(bytes);
        }
        Send(ms.ToArray());
    }

    private void SendFloat(string address, float value)
    {
        SendFloatArray(address, new[] { value });
    }

    private void SendInt(string address, int value)
    {
        var addrBytes = OscString(address);
        var typeBytes = OscString(",i");
        var valBytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian) Array.Reverse(valBytes);

        using var ms = new MemoryStream();
        ms.Write(addrBytes);
        ms.Write(typeBytes);
        ms.Write(valBytes);
        Send(ms.ToArray());
    }

    private void Send(byte[] data)
    {
        _udpClient?.Send(data, data.Length, _endpoint);
    }

    private static byte[] OscString(string s)
    {
        var bytes = Encoding.ASCII.GetBytes(s + "\0");
        // Pad to multiple of 4
        int padded = ((bytes.Length + 3) / 4) * 4;
        var result = new byte[padded];
        Array.Copy(bytes, result, bytes.Length);
        return result;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Disconnect();
            _disposed = true;
        }
    }
}
