using AmbiHub.Core;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace AmbiHub.Audio;

/// <summary>Захват звука ПК (WASAPI loopback) и анализ спектра для светомузыки.</summary>
public sealed class AudioAnalyzer : IDisposable
{
    private const int FftSize = 2048;
    private const int BandCount = 16;

    private WasapiLoopbackCapture? _capture;
    private readonly float[] _ring = new float[FftSize];
    private int _ringPos;
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly float[] _bands = new float[BandCount];
    private readonly float[] _bandPeak = Enumerable.Repeat(0.05f, BandCount).ToArray();
    private float _bassPeak = 0.05f, _levelPeak = 0.05f, _bassAvg;
    private int _sampleRate = 48000;
    private long _lastRestart;

    public float[] Bands { get; } = new float[BandCount];
    public float Bass { get; private set; }
    public float Level { get; private set; }
    /// <summary>Счётчик ударов (для смены цвета в такт).</summary>
    public int Beats { get; private set; }
    public bool Running => _capture != null;

    /// <summary>Поток WASAPI сообщил об остановке (например, сменилось устройство вывода).</summary>
    private volatile bool _died;

    public void Ensure(bool needed)
    {
        if (_died)
        {
            _died = false;
            Stop();
        }
        if (needed && _capture == null)
        {
            if (Environment.TickCount64 - _lastRestart < 3000) return;
            _lastRestart = Environment.TickCount64;
            Start();
        }
        else if (!needed && _capture != null)
        {
            Stop();
        }
    }

    private void Start()
    {
        try
        {
            var cap = new WasapiLoopbackCapture();
            _sampleRate = cap.WaveFormat.SampleRate;
            int channels = cap.WaveFormat.Channels;
            bool isFloat = cap.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat
                           || (cap.WaveFormat.Encoding == WaveFormatEncoding.Extensible && cap.WaveFormat.BitsPerSample == 32);
            int bps = cap.WaveFormat.BitsPerSample / 8;
            cap.DataAvailable += (_, e) => OnData(e.Buffer, e.BytesRecorded, channels, isFloat, bps);
            // Событие приходит в потоке захвата: здесь нельзя ни блокироваться, ни вызывать Dispose
            // (Dispose ждёт завершения этого же потока). Только ставим флаг, остальное сделает Ensure.
            cap.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) Log.Warn("Звук: захват остановлен — " + e.Exception.Message);
                if (ReferenceEquals(_capture, cap)) _died = true;
            };
            cap.StartRecording();
            _capture = cap;
            Log.Info($"Звук: захват {cap.WaveFormat}");
        }
        catch (Exception ex)
        {
            Log.Warn("Звук: не удалось начать захват — " + ex.Message);
            _capture = null;
        }
    }

    private void Stop()
    {
        var cap = _capture;
        _capture = null;
        Array.Clear(Bands);
        Bass = Level = 0;
        if (cap == null) return;
        // Останавливаем в фоне: ожидание потока WASAPI не должно задерживать главный цикл.
        Task.Run(() =>
        {
            try { cap.StopRecording(); } catch { }
            try { cap.Dispose(); } catch (Exception ex) { Log.Warn("Звук: ошибка остановки — " + ex.Message); }
        });
    }

    private void OnData(byte[] buf, int bytes, int channels, bool isFloat, int bps)
    {
        int frameBytes = bps * channels;
        if (frameBytes == 0) return;
        int frames = bytes / frameBytes;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int o = f * frameBytes + ch * bps;
                if (isFloat && bps == 4) sum += BitConverter.ToSingle(buf, o);
                else if (bps == 2) sum += BitConverter.ToInt16(buf, o) / 32768f;
                else if (bps == 4) sum += BitConverter.ToInt32(buf, o) / 2147483648f;
            }
            _ring[_ringPos] = sum / channels;
            _ringPos = (_ringPos + 1) % FftSize;
        }
        Analyze();
    }

    private void Analyze()
    {
        for (int i = 0; i < FftSize; i++)
        {
            float s = _ring[(_ringPos + i) % FftSize];
            float w = (float)FastFourierTransform.HannWindow(i, FftSize);
            _fft[i].X = s * w;
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, (int)Math.Log2(FftSize), _fft);

        double binHz = (double)_sampleRate / FftSize;
        // Логарифмические полосы 40 Гц … 14 кГц.
        double fMin = 40, fMax = 14000;
        float bassSum = 0, total = 0;
        for (int b = 0; b < BandCount; b++)
        {
            double f0 = fMin * Math.Pow(fMax / fMin, (double)b / BandCount);
            double f1 = fMin * Math.Pow(fMax / fMin, (double)(b + 1) / BandCount);
            int i0 = Math.Max(1, (int)(f0 / binHz)), i1 = Math.Max(i0 + 1, (int)(f1 / binHz));
            float m = 0;
            for (int i = i0; i < i1 && i < FftSize / 2; i++)
            {
                float mag = MathF.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y);
                if (mag > m) m = mag;
            }
            _bands[b] = m;
            total += m;
            if (f1 <= 160) bassSum += m;
        }

        // Автоусиление: делим на медленно спадающий пик.
        for (int b = 0; b < BandCount; b++)
        {
            _bandPeak[b] = Math.Max(_bands[b], _bandPeak[b] * 0.995f);
            float v = _bands[b] / Math.Max(_bandPeak[b], 0.002f);
            Bands[b] = v > Bands[b] ? v : Bands[b] * 0.85f + v * 0.15f;
        }
        _bassPeak = Math.Max(bassSum, _bassPeak * 0.996f);
        float bass = bassSum / Math.Max(_bassPeak, 0.002f);
        if (bass > 0.8f && bass > _bassAvg * 1.4f && Bass < 0.6f) Beats++;
        _bassAvg = _bassAvg * 0.95f + bass * 0.05f;
        Bass = bass > Bass ? bass : Bass * 0.82f + bass * 0.18f;
        _levelPeak = Math.Max(total, _levelPeak * 0.997f);
        float lvl = total / Math.Max(_levelPeak, 0.002f);
        Level = lvl > Level ? lvl : Level * 0.85f + lvl * 0.15f;
    }

    public void Dispose() => Stop();
}
