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
    static Mutex? single;

    [STAThread]
    public static void Main(string[] args)
    {
        // помощник датчиков (с правами администратора) и его установка — отдельные режимы без окон
        if (args.Contains("--sensors")) { Sensors.Host(); return; }
        if (Array.IndexOf(args, "--install-sensors") is var ix and >= 0) { Environment.ExitCode = Sensors.Install(ix + 1 < args.Length ? args[ix + 1] : null); return; }
        // вторая копия не нужна — первая уже в трее
        single = new Mutex(true, "Deskly.SingleInstance", out var first);
        if (!first && args.Contains("--updated"))
        {
            // после обновления старая копия ещё закрывается — подождём её
            try { first = single.WaitOne(TimeSpan.FromSeconds(15)); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first) return;
        // остаток прошлого обновления
        try { if (Environment.ProcessPath is { } p && File.Exists(p + ".old")) File.Delete(p + ".old"); } catch { }
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };
        // ошибки в фоновых задачах и вне потока интерфейса — в журнал, а не молча
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            // обрывы сети (лампа выключена, поиск по подсети) — обычное дело, не засоряем журнал
            if (e.Exception.InnerExceptions.All(x => x is System.Net.Sockets.SocketException or ObjectDisposedException or OperationCanceledException or IOException)) return;
            Log("фоновая задача: " + e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("необработанная ошибка: " + e.ExceptionObject);
        app.Startup += (_, _) => app.Begin(args.Contains("--background"));
        app.Run();
    }

    /// Тонкая тёмная полоса прокрутки, как на Mac: без стрелок, полупрозрачная ручка,
    /// при наведении шире и светлее. Стиль действует на все окна программы.
    const string ScrollStyle = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="DesklyThumb" TargetType="Thumb">
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Thumb">
                  <Border x:Name="b" CornerRadius="4" Background="#55FFFFFF"/>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="#88FFFFFF"/></Trigger>
                    <Trigger Property="IsDragging" Value="True"><Setter TargetName="b" Property="Background" Value="#AAFFFFFF"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
          <Style x:Key="DesklyPage" TargetType="RepeatButton">
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
              <Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></Setter.Value>
            </Setter>
          </Style>
          <Style TargetType="ScrollBar">
            <Setter Property="Background" Value="Transparent"/>
            <Style.Triggers>
              <Trigger Property="Orientation" Value="Vertical">
                <Setter Property="Width" Value="12"/>
                <Setter Property="MinWidth" Value="12"/>
                <Setter Property="Template">
                  <Setter.Value>
                    <ControlTemplate TargetType="ScrollBar">
                      <Grid Background="Transparent">
                        <Track x:Name="PART_Track" IsDirectionReversed="True" Margin="0,6,0,6">
                          <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource DesklyPage}" Command="ScrollBar.PageUpCommand"/></Track.DecreaseRepeatButton>
                          <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource DesklyPage}" Command="ScrollBar.PageDownCommand"/></Track.IncreaseRepeatButton>
                          <Track.Thumb><Thumb x:Name="t" Style="{StaticResource DesklyThumb}" Width="5" HorizontalAlignment="Right" Margin="0,0,3,0"/></Track.Thumb>
                        </Track>
                      </Grid>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="t" Property="Width" Value="8"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Trigger>
              <Trigger Property="Orientation" Value="Horizontal">
                <Setter Property="Height" Value="12"/>
                <Setter Property="MinHeight" Value="12"/>
                <Setter Property="Template">
                  <Setter.Value>
                    <ControlTemplate TargetType="ScrollBar">
                      <Grid Background="Transparent">
                        <Track x:Name="PART_Track" Margin="6,0,6,0">
                          <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource DesklyPage}" Command="ScrollBar.PageLeftCommand"/></Track.DecreaseRepeatButton>
                          <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource DesklyPage}" Command="ScrollBar.PageRightCommand"/></Track.IncreaseRepeatButton>
                          <Track.Thumb><Thumb x:Name="t" Style="{StaticResource DesklyThumb}" Height="5" VerticalAlignment="Bottom" Margin="0,0,0,3"/></Track.Thumb>
                        </Track>
                      </Grid>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="t" Property="Height" Value="8"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Trigger>
            </Style.Triggers>
          </Style>
        </ResourceDictionary>
        """;

    void Begin(bool background)
    {
        try { Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Parse(ScrollStyle)); }
        catch (Exception e) { Log("стиль прокрутки: " + e); }
        var home = Home.Shared;
        tray = new Forms.NotifyIcon
        {
            Text = "Deskly", Visible = true,
            Icon = LoadIcon(),
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        tray.ContextMenuStrip.Items.Add("Открыть Deskly", null, (_, _) => ShowMain());
        var screenItem = new Forms.ToolStripMenuItem("Цвета экрана сзади", null, (_, _) =>
        {
            ScreenSync.Shared.Toggle();
            // не включились (лампа не на связи) — сказать, даже если окно закрыто
            if (!ScreenSync.Shared.Enabled && ScreenSync.Shared.Problem is { } p) tray?.ShowBalloonTip(5000, "Цвета экрана", p, Forms.ToolTipIcon.Warning);
        });
        var widgetItem = new Forms.ToolStripMenuItem("Виджеты на рабочем столе", null, (_, _) =>
        {
            home.Settings.WidgetsHidden = !home.Settings.WidgetsHidden; home.Settings.Save(); WidgetManager.Apply(); home.NotifyUi();
        });
        tray.ContextMenuStrip.Items.Add(screenItem);
        tray.ContextMenuStrip.Items.Add(widgetItem);
        // галочки — что сейчас включено
        tray.ContextMenuStrip.Opening += (_, _) => { screenItem.Checked = ScreenSync.Shared.Enabled; widgetItem.Checked = !home.Settings.WidgetsHidden; };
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
        DeviceImages.ExtractPersonal();
        // без ключа тоже: лампа на мониторе по сети, заряд, подсветка — работают без Яндекса
        home.Start();
        // Deskly на других компьютерах: кто шлёт на лампу цвета экрана — только если лампа есть
        // (иначе Windows зря спросит разрешение на сеть)
        if (!string.IsNullOrEmpty(home.Settings.YeelightHost)) LanPresence.Shared.Start();
        // выход из Windows: вернуть вентиляторам «авто» и подсветке прежний цвет
        SessionEnding += (_, _) => Cleanup();
        if (home.Settings.RgbMode != "none") Rgb.Shared.Start();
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
        WidgetManager.Migrate();
        WidgetManager.Apply();
        if (!background || home.NeedsToken) ShowMain();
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

    /// Открыть окно на странице «Виджеты»
    public void ShowWidgets()
    {
        ShowMain();
        main?.Go("widgets");
    }

    public static void ReleaseSingleInstance()
    {
        try { single?.ReleaseMutex(); } catch { }
        single?.Dispose(); single = null;
    }

    /// Вернуть всё, что Deskly поменял «на время»: вентиляторы — плате, заднюю подсветку — как была
    void Cleanup()
    {
        if (SysMon.Shared.ManualFans) { try { Task.Run(() => SysMon.Shared.SetAllFans(null)).Wait(2500); } catch { } }
        if (ScreenSync.Shared.Enabled) { ScreenSync.Shared.Stop(); Thread.Sleep(300); }
    }

    public void Quit()
    {
        Cleanup();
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
            lock (traceLock)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
                Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, "errors.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1_000_000) File.Move(f, f + ".old", true);
                File.AppendAllText(f, $"{DateTime.Now:u} {text}\n\n");
            }
        }
        catch { }
    }
}
