using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace BlueMitts;

sealed partial class Program : Application
{
    readonly CancellationTokenSource shutdown = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Forms.NotifyIcon tray = new();
    readonly Forms.ContextMenuStrip menu = new();
    Atlas atlas = null!;
    Skin selected = Skin.All[0];
    Gallery? gallery;
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--hook")) { Bridge.Forward(); return; }
        using var instance = new Mutex(true, Bridge.MutexName("Desktop"), out bool first);
        if (!first)
        {
            try { Bridge.Send(new Signal(new string('0',20),"",Mood.Idle,args.Contains("--gallery") ? "gallery" : "show","",0)).GetAwaiter().GetResult(); }
            catch (Exception) { }
            return;
        }
        var app = new Program { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        (selected, atlas) = Skin.Load();
        UpdateTray();
        menu.Items.Add("宠物资源…", null, (_,_) => OpenGallery());
        var pause = menu.Items.Add("暂停显示", null, (_,_) => SetPaused(!hidden));
        var preview = menu.Items.Add("播放双宠演示", null, (_,_) => Demo());
        menu.Items.Add("恢复右下角排列", null, (_,_) =>
        {
            foreach (var pet in pets.Values) pet.Moved = false;
            Layout();
        });
        var sizes = new Forms.ToolStripMenuItem("桌宠大小");
        foreach (int pixels in new[] { 112,146,188 })
            sizes.DropDownItems.Add(pixels + " px", null, (_,_) => { size = pixels; Layout(); });
        menu.Items.Add(sizes);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var integration = new Forms.ToolStripMenuItem("Cursor 集成");
        var configure = integration.DropDownItems.Add("连接 Cursor…", null, (_,_) => Configure());
        menu.Items.Add(integration);
        menu.Items.Add("退出", null, (_,_) => Shutdown());
        menu.Opening += (_,_) =>
        {
            pause.Text = hidden ? "恢复显示" : "暂停显示";
            preview.Enabled = !hidden;
            configure.Text = Hooks.Installed() ? "移除桌宠 Hooks…" : "连接 Cursor…";
        };
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_,_) => Demo();
        tray.Visible = true;
        timer.Tick += (_,_) => Animate();
        _ = Bridge.Listen(signal => Dispatcher.BeginInvoke(() => Receive(signal)), shutdown.Token);
        if (e.Args.Contains("--gallery")) OpenGallery();
        else if (e.Args.Contains("--demo") || (!e.Args.Contains("--quiet") && !Hooks.Installed())) Demo();
    }

    void UpdateTray()
    {
        var old = tray.Icon;
        tray.Icon = atlas.TrayIcon();
        old?.Dispose();
        UpdateTip();
    }

    void UpdateTip() => tray.Text = selected.Name + (hidden ? " · 已暂停，右键恢复显示" : " · 右键设置，双击演示");

    Atlas ApplySkin(Skin skin, Atlas? prepared = null)
    {
        if (selected == skin && prepared == null) return atlas;
        var next = prepared ?? skin.OpenAtlas();
        skin.Save();
        selected = skin;
        atlas = next;
        foreach (var pet in pets.Values) pet.SetAtlas(atlas);
        UpdateInterval();
        UpdateTray();
        return atlas;
    }

    void OpenGallery()
    {
        if (gallery == null)
        {
            gallery = new Gallery(selected, atlas, ApplySkin);
            gallery.Closed += (_,_) => gallery = null;
            gallery.Show();
        }
        if (gallery.WindowState == WindowState.Minimized) gallery.WindowState = WindowState.Normal;
        gallery.Activate();
    }

    void Configure()
    {
        bool enable = !Hooks.Installed();
        string detail = enable
            ? "将为当前用户的 Cursor 添加桌宠事件。所有本地项目都会触发。仅把临时标识和动画事件传给本机桌宠。"
            : "将从当前用户的 Cursor 配置中移除本目录注册的桌宠事件。";
        if (MessageBox.Show(detail + "\n\n" + Hooks.FilePath + "\n\n继续吗？", "BlueMitts",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            Hooks.Set(enable, Hooks.FilePath);
            tray.ShowBalloonTip(3500,"BlueMitts", enable ? "已连接。请在 Cursor 开始一轮新对话。" : "已断开 Cursor。",Forms.ToolTipIcon.Info);
        }
        catch (Exception ex) { MessageBox.Show("请检查 hooks.json 和写入权限。\n" + ex.Message, "配置未完成"); }
    }

    void Layout()
    {
        var area = SystemParameters.WorkArea;
        int i = 0;
        foreach (var pet in pets.Values)
        {
            pet.SetSize(size);
            if (pet.Moved) continue;
            int columns = Math.Max(1,(int)((area.Width-24)/(pet.Width+4)));
            pet.Left = area.Right-16-pet.Width-(i%columns)*(pet.Width+4);
            pet.Top = Math.Max(area.Top, area.Bottom-14-pet.Height-(i/columns)*(pet.Height+6));
            i++;
        }
    }

    Pet CreatePet(int index, bool demo) => new(atlas, index, demo, () => menu.Show(Forms.Cursor.Position));

    protected override void OnExit(ExitEventArgs e)
    {
        demoGeneration++;
        shutdown.Cancel();
        timer.Stop();
        tray.Visible = false;
        tray.Icon?.Dispose();
        tray.Dispose();
        menu.Dispose();
        base.OnExit(e);
    }
}
