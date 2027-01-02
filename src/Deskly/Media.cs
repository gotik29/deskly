using System.IO;
using System.Windows.Media.Imaging;
using NAudio.Dsp;
using NAudio.Wave;
using Windows.Media.Control;

namespace Deskly;

/// Что играет сейчас — в любом плеере (Spotify, Яндекс Музыка, браузер…) через системные
/// «Элементы управления мультимедиа» Windows
public sealed class Media
{
    public static Media Shared { get; } = new();

    public bool HasSession { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Source { get; private set; } = "";
    public bool Playing { get; private set; }
    public BitmapImage? Cover { get; private set; }
    public event Action? Changed;

    GlobalSystemMediaTransportControlsSessionManager? manager;
    GlobalSystemMediaTransportControlsSession? session;
    bool started;

    public async void Start()
    {
        if (started) return;
        started = true;
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => Ui.Post(Attach);
            Attach();
        }
        catch (Exception e) { App.Trace("музыка: " + e.Message); }
    }

    void Attach()
    {
        var s = manager?.GetCurrentSession();
        if (!ReferenceEquals(s, session))
        {
            if (session != null) { session.MediaPropertiesChanged -= OnProps; session.PlaybackInfoChanged -= OnPlayback; }
            session = s;
            if (session != null) { session.MediaPropertiesChanged += OnProps; session.PlaybackInfoChanged += OnPlayback; }
        }
        _ = Update();
    }

    void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Ui.Post(() => _ = Update());
    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Ui.Post(() => _ = Update());

    int generation;

    async Task Update()
    {
        // быстрые смены трека: показываем только результат последнего запроса
        var my = ++generation;
        string title = "", artist = "", app = ""; bool playing = false; BitmapImage? cover = null;
        var s = session;
        if (s != null)
        {
            try
            {
                var props = await s.TryGetMediaPropertiesAsync();
                title = props?.Title ?? ""; artist = props?.Artist ?? "";
                playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                app = AppName(s.SourceAppUserModelId);
                if (props?.Thumbnail != null)
                {
                    using var ras = await props.Thumbnail.OpenReadAsync();
                    using var net = ras.AsStreamForRead();
                    var ms = new MemoryStream();
                    await net.CopyToAsync(ms);
                    ms.Position = 0;
                    cover = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        var b = new BitmapImage();
                        b.BeginInit(); b.StreamSource = ms; b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 128; b.EndInit(); b.Freeze();
                        return b;
                    });
                }
            }
            catch { }
        }
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            if (my != generation) return;
            HasSession = s != null && (title.Length > 0 || playing);
            Title = title; Artist = artist; Source = app; Playing = playing; Cover = cover;
            Visualizer.Shared.SetActive(playing);
            Changed?.Invoke();
        });
    }

    /// «Spotify.exe» / «Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic» → понятное имя
    static string AppName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        var n = id.ToLowerInvariant();
        if (n.Contains("spotify")) return "Spotify";
        if (n.Contains("yandex")) return "Яндекс";
        if (n.Contains("chrome")) return "Chrome";
        if (n.Contains("msedge")) return "Edge";
        if (n.Contains("firefox")) return "Firefox";
        if (n.Contains("zunemusic")) return "Медиаплеер";
        if (n.Contains("vlc")) return "VLC";
        if (n.Contains("telegram")) return "Telegram";
        var s = id.Split('!')[0].Split('\\').Last();
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
    }

    public async Task Previous() { try { if (session != null) await session.TrySkipPreviousAsync(); } catch { } }
    public async Task Next() { try { if (session != null) await session.TrySkipNextAsync(); } catch { } }
    public async Task PlayPause() { try { if (session != null) await session.TryTogglePlayPauseAsync(); } catch { } }
}

/// Живая диаграмма звука: то, что играет в колонках (WASAPI loopback), разложенное по частотам.
/// Пишем звук, только пока есть виджет и что-то играет.
public sealed class Visualizer
{
    public static Visualizer Shared { get; } = new();

    /// Уровни полос 0…1 (читает поток интерфейса, пишет поток звука — обмен целым массивом)
    public float[] Levels { get; private set; } = new float[32];
    const int Bands = 32;
    readonly Complex[] fft = new Complex[N];
    static readonly float[] Hann = Enumerable.Range(0, N).Select(i => 0.5f * (1 - MathF.Cos(2 * MathF.PI * i / (N - 1)))).ToArray();
    string? deviceId;
    System.Threading.Timer? watch;

    WasapiLoopbackCapture? capture;
    int subscribers;
    bool active;
    const int N = 2048;          // размер окна FFT
    readonly float[] ring = new float[N];
    int pos;
    float[] smooth = new float[32];

    public void Subscribe() { subscribers++; Update(); }
    public void Unsubscribe() { subscribers = Math.Max(0, subscribers - 1); Update(); }
    public void SetActive(bool playing) { active = playing; Update(); }

    void Update()
    {
        var want = subscribers > 0 && active;
        if (want && capture == null) StartCapture();
        else if (!want && capture != null) StopCapture();
    }

    void StartCapture()
    {
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            deviceId = dev.ID;
            capture = new WasapiLoopbackCapture(dev);
            capture.DataAvailable += OnData;
            // устройство выдернули — перезапускаем захват на новом
            // только своё событие: запоздалая остановка прошлого захвата не должна убить текущий
            var c = capture;
            c.RecordingStopped += (_, _) => Ui.Post(() => { if (capture == c) { StopCapture(); Update(); } });
            capture.StartRecording();
            // переключили колонки на наушники — раз в 3 с проверяем устройство по умолчанию
            watch ??= new System.Threading.Timer(_ => CheckDevice(), null, 3000, 3000);
        }
        catch (Exception e) { App.Trace("диаграмма: " + e.Message); capture = null; }
    }

    void CheckDevice()
    {
        if (capture == null) return;
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            var id = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia).ID;
            if (id != deviceId) Ui.Post(() => { StopCapture(); Update(); });
        }
        catch { }
    }

    void StopCapture()
    {
        watch?.Dispose(); watch = null;
        try { capture?.StopRecording(); capture?.Dispose(); } catch { }
        capture = null;
        Levels = new float[Levels.Length];
        smooth = new float[smooth.Length];
    }

    /// Когда пришёл последний звук — в тишине столбики плавно опускаются
    public DateTime LastData { get; private set; }

    void OnData(object? sender, WaveInEventArgs e)
    {
        LastData = DateTime.Now;
        var c = capture;
        if (c == null) return;
        var fmt = c.WaveFormat;
        var ch = Math.Max(1, fmt.Channels);
        if (fmt.Encoding != WaveFormatEncoding.IeeeFloat || fmt.BitsPerSample != 32) return;
        int frames = e.BytesRecorded / 4 / ch;
        for (int i = 0; i < frames; i++)
        {
            float sum = 0;
            for (int k = 0; k < ch; k++) sum += BitConverter.ToSingle(e.Buffer, (i * ch + k) * 4);
            ring[pos] = sum / ch;
            pos = (pos + 1) % N;
        }
        Analyze(fmt.SampleRate);
    }

    void Analyze(int rate)
    {
        var buf = fft;   // один буфер и заранее посчитанное окно — без выделений на каждый пакет звука
        for (int i = 0; i < N; i++)
        {
            buf[i].X = ring[(pos + i) % N] * Hann[i];
            buf[i].Y = 0;
        }
        FastFourierTransform.FFT(true, 11, buf);
        var bands = Bands;
        var outLv = new float[bands];
        // полосы по логарифмической шкале 40 Гц…16 кГц — как слышит ухо
        double fMin = 40, fMax = Math.Min(16000, rate / 2.0);
        for (int b = 0; b < bands; b++)
        {
            double f1 = fMin * Math.Pow(fMax / fMin, b / (double)bands), f2 = fMin * Math.Pow(fMax / fMin, (b + 1) / (double)bands);
            int i1 = Math.Max(1, (int)(f1 * N / rate)), i2 = Math.Max(i1 + 1, (int)(f2 * N / rate));
            double peak = 0;
            for (int i = i1; i < i2 && i < N / 2; i++) peak = Math.Max(peak, Math.Sqrt(buf[i].X * buf[i].X + buf[i].Y * buf[i].Y));
            // в децибелы: −60…0 дБ → 0…1
            var db = 20 * Math.Log10(peak + 1e-9) + 20;
            var v = (float)Math.Clamp((db + 60) / 60, 0, 1);
            var prev = b < smooth.Length ? smooth[b] : 0;
            // быстро вверх, плавно вниз
            var s = v > prev ? prev + (v - prev) * 0.6f : prev + (v - prev) * 0.15f;
            if (b < smooth.Length) smooth[b] = s;
            outLv[b] = s;
        }
        Levels = outLv;
    }
}
