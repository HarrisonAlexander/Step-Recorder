using System;
using NAudio.Wave;

namespace StepRecorder;

// Microphone capture for narration. One continuous 16 kHz mono WAV from the moment the mic is
// first turned on; while muted or paused, silence is written instead of the input, so a position
// in the file always maps to wall-clock time (Started + offset) and can be matched to steps.
public sealed class AudioRecorder : IDisposable
{
    private readonly WaveIn _in;
    private readonly WaveFileWriter _writer;
    private readonly object _lock = new();
    private volatile bool _muted;
    private bool _disposed;

    public DateTime Started { get; private set; }
    public string Path { get; }
    public bool Muted { get => _muted; set => _muted = value; }

    public AudioRecorder(string path)
    {
        Path = path;
        _in = new WaveIn { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 100 };
        _writer = new WaveFileWriter(path, _in.WaveFormat);
        _in.DataAvailable += (_, e) =>
        {
            lock (_lock)
            {
                if (_disposed) return;
                if (_muted) _writer.Write(new byte[e.BytesRecorded], 0, e.BytesRecorded);
                else _writer.Write(e.Buffer, 0, e.BytesRecorded);
            }
        };
    }

    public static bool MicrophoneAvailable => WaveIn.DeviceCount > 0;

    public void Start()
    {
        Started = DateTime.Now;
        _in.StartRecording();
    }

    public void Dispose()
    {
        try { _in.StopRecording(); } catch { }
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Dispose();
        }
        _in.Dispose();
    }
}
