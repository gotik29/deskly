using System.IO;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Deskly;

/// Точка входа: значок у часов, главное окно, виджет на рабочем столе.
/// Запуск с --background (автозапуск) — без главного окна, только значок и виджет.
public sealed class App : Application
{
    public static new App Current => (App)Application.Current;

    Forms.NotifyIcon? tray;
    MainWindow? main;
    WidgetWindow? widget;
    static Mutex? single;

    [STAThread]
    public static void Main(string[] args)
    {
        // вторая копия не нужна — первая уже в трее
        single = new Mutex(true, "Deskly.SingleInstance", out var first);
        if (!first) return;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };
        app.Startup += (_, _) => app.Begin(args.Contains("--background"));
        app.Run();
    }

    void Begin(bool background)
    {
        var home = Home.Shared;
        tray = new Forms.NotifyIcon
        {
            Text = "Deskly", Visible = true,
            Icon = LoadIcon(),
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        tray.ContextMenuStrip.Items.Add("Открыть Deskly", null, (_, _) => ShowMain());
        tray.ContextMenuStrip.Items.Add("Цвета экрана сзади вкл/выкл", null, (_, _) => ScreenSync.Shared.Toggle());
        tray.ContextMenuStrip.Items.Add("Виджет на рабочем столе", null, (_, _) =>
        {
            home.Settings.ShowWidget = !home.Settings.ShowWidget; home.Settings.Save(); ApplyWidget();
        });
        tray.ContextMenuStrip.Items.Add("Открыть папку с журналом", null, (_, _) =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
            Directory.CreateDirectory(dir);
            Deskly.MainWindow.Open(dir);
        });
        tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        tray.ContextMenuStrip.Items.Add("Выход", null, (_, _) => Quit());
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowMain(); };

        Trace($"запуск Deskly {Updater.Format(Updater.Current)}");
        if (home.HasToken) home.Start();
        // вышло обновление — уведомление у часов (один раз на версию), клик открывает окно с плашкой
        string? notified = null;
        Updater.Shared.Changed += () =>
        {
            var up = Updater.Shared;
            if (up.State != Updater.Status.Available || up.Latest == null || up.Latest == notified || up.Latest == home.Settings.DismissedUpdate) return;
            notified = up.Latest;
            tray?.ShowBalloonTip(8000, "Вышло обновление Deskly " + up.Latest, "Нажмите, чтобы открыть и обновить", Forms.ToolTipIcon.Info);
        };
        tray.BalloonTipClicked += (_, _) => ShowMain();
        Updater.Shared.StartChecking();
        ApplyWidget();
        if (!background || !home.HasToken) ShowMain();
    }

    static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var s = GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (s != null) return new System.Drawing.Icon(s);
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    public void ShowMain()
    {
        if (main == null)
        {
            main = new MainWindow();
            main.Closed += (_, _) => main = null;   // закрыли окно — программа остаётся в трее
        }
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
    }

    public void ApplyWidget()
    {
        if (Home.Shared.Settings.ShowWidget)
        {
            widget ??= new WidgetWindow();
            widget.Show();
        }
        else
        {
            widget?.Close();
            widget = null;
        }
    }

    public void Quit()
    {
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        Shutdown();
    }

    static readonly object traceLock = new();

    /// Журнал работы (связь с лампой, цвета экрана): %APPDATA%\Deskly\deskly.log, до 1 МБ
    public static void Trace(string text)
    {
        try
        {
            lock (traceLock)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
                Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, "deskly.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1_000_000) File.Move(f, f + ".old", true);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}\n");
            }
        }
        catch { }
    }

    static void Log(string text)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "errors.log"), $"{DateTime.Now:u} {text}\n\n");
        }
        catch { }
    }
}
