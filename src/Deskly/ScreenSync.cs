using System.Runtime.InteropServices;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Deskly;

/// Цвета экрана на задней подсветке лампы на мониторе — как на Mac.
///
/// Экран 6 раз в секунду уменьшается до 48×27 точек (GDI StretchBlt с усреднением — почти
/// не грузит процессор), из них берётся средний цвет: яркие и насыщенные точки весят больше
/// серых, иначе всё сливается в бежевый. Лампе — не чаще раза в секунду и только при заметной
/// смене цвета: 60 команд в минуту — её лимит на соединение, а короткий переход (300 мс)
/// оставляет паузу, чтобы пульт лампы продолжал работать.
public sealed class ScreenSync
{
    public static ScreenSync Shared { get; } = new();

    public bool Enabled { get; private set; }
    /// Что мешает — показываем под переключателем
    public string? Problem { get; private set; }
    int sentCount, grabFails;
    readonly object gate = new();

    Yeelight Lamp => Home.Shared.Lamp;
    Settings Settings => Home.Shared.Settings;
    CancellationTokenSource? run;
    (bool On, int Rgb, int Bright, bool ColorMode, int Ct)? saved;
    double r, g, b;
    int sentRgb = -1;
    DateTime lastSent = DateTime.MinValue;

    /// Экраны: (имя устройства, подпись)
    ScreenSync()
    {
        Lamp.BackPowerOff += () => Home.Shared.NotifyUi();
        Lamp.BackPowerOff += () => System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => Stop(byRemote: true));
    }

    public static List<(string Id, string Title)> Screens() =>
        Forms.Screen.AllScreens.Select((s, i) => (s.DeviceName,
            $"Экран {i + 1}{(s.Primary ? " (основной)" : "")} · {s.Bounds.Width}×{s.Bounds.Height}")).ToList();

    public string? ScreenId =>
        Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Settings.ScreenSyncDisplay)?.DeviceName
        ?? Forms.Screen.PrimaryScreen?.DeviceName;

    public void Toggle() { if (Enabled) Stop(); else Start(); }

    /// Каждый снимок экрана (сглаженный цвет) — для подсветки компьютера; приходит с фонового потока
    public event Action<Color>? Sampled;
    bool rgbWants;

    /// Подсветке компьютера нужны цвета экрана — снимаем экран, даже если лампе они не нужны
    public void WantSamples(bool want) { rgbWants = want; EnsureLoop(); }

    /// Снимаем экран, пока цвета нужны лампе или подсветке компьютера
    readonly object loopLock = new();

    void EnsureLoop()
    {
        lock (loopLock) EnsureLoopLocked();
    }

    void EnsureLoopLocked()
    {
        var need = Enabled || rgbWants;
        if (need && run == null)
        {
            run = new CancellationTokenSource();
            var ct = run.Token;
            _ = Task.Run(() => Loop(ct));
        }
        else if (!need && run != null) { run.Cancel(); run = null; }
    }

    public void Start()
    {
        if (Enabled) return;
        if (!Lamp.Reachable)
        {
            Problem = Lamp.Searching ? "Лампа ещё ищется в сети — попробуйте через несколько секунд" : "Лампа на мониторе не на связи по сети — без этого задняя подсветка недоступна";
            App.Trace("экран: не включаю — лампа не на связи");
            Home.Shared.NotifyUi();
            return;
        }
        Problem = null; sentCount = 0; grabFails = 0;
        App.Trace($"экран: включаю, экран {ScreenId}");
        saved = (Lamp.BgOn, Lamp.BgRgb, Lamp.BgBright, Lamp.BgColorMode, Lamp.BgCt);
        Enabled = true;
        Lamp.ScreenSyncActive = true;
        if (!Lamp.BgOn) Lamp.SetBackPower(true);
        // на подсветке цвета экрана всегда на полной яркости
        if (Lamp.BgBright != 100) Lamp.SetBackBright(100);
        sentRgb = -1;
        EnsureLoop();
        LanPresence.Shared.Start();
        LanPresence.Shared.ScreenChanged(true);   // сказать Deskly на других компьютерах — пусть уступят лампу
        Home.Shared.NotifyUi();
    }

    /// byRemote — заднюю часть выключили пультом: состояние «до» не возвращаем
    public void Stop(bool byRemote = false)
    {
        if (!Enabled) return;
        // под замком: фоновый кадр не отправит цвет после восстановления подсветки
        lock (gate) { Enabled = false; }
        Lamp.ScreenSyncActive = false;
        App.Trace($"экран: выключаю (пульт: {byRemote}), отправлено цветов {sentCount}");
        EnsureLoop();
        LanPresence.Shared.ScreenChanged(false);
        if (!byRemote && saved is { } s && Lamp.Reachable)
            Lamp.ApplyBack(s.On, s.Bright, s.ColorMode ? s.Rgb : null, s.ColorMode ? null : s.Ct);
        saved = null;
        Home.Shared.NotifyUi();
    }

    /// Сменили экран в настройках
    public void SelectScreen(string id)
    {
        Settings.ScreenSyncDisplay = id; Settings.Save();
        Home.Shared.NotifyUi();
    }

    async Task Loop(CancellationToken ct)
    {
        Grabber grabber;
        try { grabber = new Grabber(); }
        catch (Exception e)
        {
            App.Trace("экран: " + e.Message);
            Problem = "Не получается снять экран — перезапустите Deskly";
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => { rgbWants = false; Stop(); run = null; });
            return;
        }
        using var _g = grabber;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == ScreenId) ?? Forms.Screen.PrimaryScreen;
                var c = screen != null ? grabber.Average(screen.Bounds) : null;
                if (c is { } col) { grabFails = 0; Frame(col); }
                else if (++grabFails == 30)
                {
                    App.Trace($"экран: не получается снять экран {screen?.DeviceName} {screen?.Bounds}");
                    Problem = "Не получается снять экран — он заблокирован или показывает защищённое видео";
                    Home.Shared.NotifyUi();
                }
            }
            catch (Exception e)
            {
                // экран заблокирован или сменился — пропускаем кадр
                if (++grabFails == 30) App.Trace("экран: ошибка снимка: " + e.Message);
            }
            // ~3 снимка в секунду хватает (лампе цвет уходит не чаще раза в 1,3 с); лампа пропала
            // или экран не снимается — реже, чтобы не тратить процессор впустую
            var pause = grabFails > 0 ? 1500 : rgbWants ? 330 : !Lamp.Reachable ? 1500 : 330;
            try { await Task.Delay(pause, ct); } catch { return; }
        }
    }

    void Frame((double R, double G, double B) c)
    {
        // сглаживание: цвет меняется плавно, но успевает за сменой сцены
        const double k = 0.45;
        r += (c.R - r) * k; g += (c.G - g) * k; b += (c.B - b) * k;
        // цвет — на полную насыщенность по самому яркому каналу
        var mx = Math.Max(Math.Max(r, g), Math.Max(b, 0.001));
        var rgb = ((int)(r / mx * 255) << 16) | ((int)(g / mx * 255) << 8) | (int)(b / mx * 255);
        Sampled?.Invoke(Palette.FromRgb(rgb));
        if (!Enabled) return;
        if (!Lamp.Reachable) { if (sentCount > 0 && Problem == null) { Problem = "Лампа пропала из сети — жду, пока вернётся"; Home.Shared.NotifyUi(); } return; }
        var now = DateTime.Now;
        // раз в 1,3 с: запас под лимит лампы (60 команд в минуту) для команд пользователя
        if (Distance(rgb, sentRgb) > 12 && (now - lastSent).TotalSeconds >= 1.3)
        {
            lock (gate) { if (!Enabled) return; Lamp.SendScreenColor(rgb); }
            sentRgb = rgb; lastSent = now;
            if (++sentCount <= 3 || sentCount % 60 == 0) App.Trace($"экран: цвет #{rgb:X6} (всего {sentCount})");
            if (Problem != null) { Problem = null; Home.Shared.NotifyUi(); }
        }
    }

    static int Distance(int a, int b2) => b2 < 0 ? int.MaxValue
        : Math.Abs((a >> 16 & 255) - (b2 >> 16 & 255)) + Math.Abs((a >> 8 & 255) - (b2 >> 8 & 255)) + Math.Abs((a & 255) - (b2 & 255));

    /// Снимок экрана в 48×27 через GDI и средний цвет
    sealed class Grabber : IDisposable
    {
        const int W = 48, H = 27;
        readonly IntPtr memDc, bitmap, old, bits;
        readonly byte[] px = new byte[W * H * 4];   // один буфер на все кадры

        public Grabber()
        {
            var screenDc = GetDC(IntPtr.Zero);
            memDc = CreateCompatibleDC(screenDc);
            var bmi = new BITMAPINFO { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
            bitmap = CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) { ReleaseDC(IntPtr.Zero, screenDc); DeleteDC(memDc); throw new InvalidOperationException("нет памяти под снимок экрана"); }
            old = SelectObject(memDc, bitmap);
            SetStretchBltMode(memDc, 4);   // HALFTONE — честное усреднение, а не выборка точек
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        public (double, double, double)? Average(System.Drawing.Rectangle area)
        {
            var screenDc = GetDC(IntPtr.Zero);
            try
            {
                if (!StretchBlt(memDc, 0, 0, W, H, screenDc, area.X, area.Y, area.Width, area.Height, 0x00CC0020)) return null;
            }
            finally { ReleaseDC(IntPtr.Zero, screenDc); }
            GdiFlush();   // дождаться, пока GDI дорисует кадр
            Marshal.Copy(bits, px, 0, px.Length);
            double sr = 0, sg = 0, sb = 0, sw = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double bl = px[i] / 255.0, gr = px[i + 1] / 255.0, rd = px[i + 2] / 255.0;
                double mx = Math.Max(rd, Math.Max(gr, bl)), mn = Math.Min(rd, Math.Min(gr, bl));
                var w = 0.05 + (mx - mn) * mx * 4;
                sr += rd * w; sg += gr * w; sb += bl * w; sw += w;
            }
            return sw > 0 ? (sr / sw, sg / sw, sb / sw) : null;
        }

        public void Dispose()
        {
            SelectObject(memDc, old);
            DeleteObject(bitmap);
            DeleteDC(memDc);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int bmiColors;
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    }
}
