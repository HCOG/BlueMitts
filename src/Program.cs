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

sealed class Program : Application
{
    readonly Dictionary<string,Pet> pets = new();
    // Only an actual end event (or the old 30-minute timeout) frees a pet for reuse.
    const string Standby = "standby";
    Pet? lastFinishing;
    readonly Dictionary<(string,string),long> ended = new();
    readonly CancellationTokenSource shutdown = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Forms.NotifyIcon tray = new();
    readonly Forms.ContextMenuStrip menu = new();
    Atlas atlas = null!;
    Skin selected = Skin.All[0];
    Gallery? gallery;
    int counter;
    int size = 146;
    bool hidden;
    int demoGeneration;

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--hook")) { Bridge.Forward(); return; }
        using var instance = new Mutex(true, @"Local\BlueMitts.Desktop", out bool first);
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

    void SetPaused(bool paused)
    {
        hidden = paused;
        UpdateTip();
        if (paused) StopDemo();
        foreach (var pet in pets.Values.ToArray())
        {
            if (paused) pet.Hide();
            else if (pet.IsEnding && pet == lastFinishing) KeepIdle(pet);
            else if (pet.IsEnding) pet.Close();
            else pet.Show();
        }
        UpdateInterval();
    }

    void UpdateInterval()
    {
        // Recompute the next frame boundary after each tick so small delays do not accumulate.
        long now = Pet.Now;
        int ms = 200;
        foreach (var pet in pets.Values) ms = Math.Min(ms, pet.NextFrameIn(now));
        ms = hidden ? 500 : Math.Max(10, ms);
        var interval = TimeSpan.FromMilliseconds(ms);
        if (timer.Interval != interval) timer.Interval = interval;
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

    void Forget(Pet pet)
    {
        var key = pets.FirstOrDefault(pair => pair.Value == pet).Key;
        if (key != null) pets.Remove(key);
        if (lastFinishing == pet) lastFinishing = null;
    }

    void KeepIdle(Pet pet)
    {
        Forget(pet);
        pet.Rest();
        pets.Add(Standby, pet);
        if (hidden || pets.Keys.Any(k => k.StartsWith("demo"))) pet.Hide();
        else if (!pet.IsVisible) pet.Show();
    }

    void Receive(Signal signal)
    {
        if (signal.Kind == "show") { Demo(); return; }
        if (signal.Kind == "gallery") { OpenGallery(); return; }
        if (Math.Abs((double)Environment.TickCount64 - signal.Time) > 10000) return;
        bool demo = signal.Chat.StartsWith("demo");
        if (!demo && pets.Keys.Any(k => k.StartsWith("demo"))) StopDemo();
        long now = Pet.Now;
        var key = (signal.Chat, signal.Turn);
        bool start = signal.Kind == "beforeSubmitPrompt";
        bool end = signal.Kind is "stop" or "sessionEnd";
        if (!start && signal.Turn != "" && ended.ContainsKey(key)) return;

        if (!pets.TryGetValue(signal.Chat, out var pet))
        {
            if (signal.Kind == "sessionEnd") return;
            if (!demo && pets.Remove(Standby, out var idle))
            {
                pet = idle;
                pet.Change(Mood.Busy);
            }
            else if (!demo && !end && lastFinishing != null)
            {
                pet = lastFinishing;
                Forget(pet);
                pet.Rest();
                pet.Change(Mood.Busy);
            }
            else
            {
                var created = new Pet(atlas, ++counter, demo, () => menu.Show(Forms.Cursor.Position));
                created.Closed += (_,_) => { Forget(created); Layout(); };
                pet = created;
            }
            pets.Add(signal.Chat,pet);
            Layout();
            if (!hidden) pet.Show();
            timer.Start();
        }
        else if (start)
        {
            if (pet.Turn != "" && pet.Turn != signal.Turn) ended[(signal.Chat,pet.Turn)] = now;
            pet.ActiveTool = "";
            pet.BusyAt = 0;
        }
        else if (pet.IsEnding || (signal.Turn != "" && pet.Turn != "" && signal.Turn != pet.Turn)) return;

        if (start) ended.Remove(key);
        if (!demo && !end) lastFinishing = null;
        if (signal.Turn != "" || start) pet.Turn = signal.Turn;
        pet.LastSeen = now;
        if (end)
        {
            if (pet.Turn != "") ended[(signal.Chat,pet.Turn)] = now;
            pet.Change(signal.Mood);
            // For simultaneous endings the latest event wins, regardless of dictionary order.
            if (pets.Values.All(p => p.IsEnding) &&
                (!demo || pets.Keys.All(k => k.StartsWith("demo")))) lastFinishing = pet;
        }
        else if (signal.Kind is "postToolUse" or "postToolUseFailure" or "subagentStop")
        {
            if (pet.ActiveTool == "" || signal.ToolId == "" || signal.ToolId == pet.ActiveTool)
                pet.FinishTool();
        }
        else
        {
            pet.ActiveTool = signal.ToolId;
            pet.BusyAt = 0;
            pet.Change(signal.Mood);
            if (signal.Kind == "afterFileEdit") pet.FinishTool();
        }
        UpdateInterval();
    }

    void Animate() => Animate(Pet.Now);

    void Animate(long now)
    {
        if (pets.Count == 1 && pets.TryGetValue(Standby, out var resting))
        {
            if (!hidden && !resting.IsVisible) resting.Show();
            resting.Tick(now, standby:true);
            UpdateInterval();
            return;
        }
        foreach (var (chat,pet) in pets.ToArray())
        {
            if (pet.Tick(now, chat == Standby, pet == lastFinishing)) continue;
            if (pet == lastFinishing || (!pet.IsEnding && !chat.StartsWith("demo") &&
                lastFinishing == null && pets.Values.All(p => p == pet || p.IsEnding)))
            {
                KeepIdle(pet);
                continue;
            }
            pet.Close();
        }
        if (!hidden && pets.Count == 1 && pets.TryGetValue(Standby, out var idle) && !idle.IsVisible)
            idle.Show();
        if (pets.Count == 0) timer.Stop();
        else UpdateInterval();
        if (ended.Count > 128)
            foreach (var key in ended.OrderBy(t => t.Value).Take(64).Select(t => t.Key).ToArray())
                ended.Remove(key);
    }

    void StopDemo()
    {
        demoGeneration++;
        foreach (var key in pets.Keys.Where(k => k.StartsWith("demo")).ToArray())
        {
            pets[key].Close();
        }
        if (!hidden && pets.TryGetValue(Standby, out var idle) && !idle.IsVisible) idle.Show();
        Layout();
    }

    async void Demo()
    {
        if (hidden) return;
        StopDemo();
        int id = demoGeneration;
        if (pets.TryGetValue(Standby, out var idle)) idle.Hide();
        if (pets.Count == 0) counter = 0;
        void Play(string chat, Mood mood) =>
            Receive(new Signal("demo"+chat,"",mood,mood >= Mood.Done ? "stop" : "demo","",Environment.TickCount64));
        Play("A",Mood.Read);
        Play("B",Mood.Write);
        await Task.Delay(3800);
        if (id != demoGeneration) return;
        Play("A",Mood.Mcp);
        Play("B",Mood.Shell);
        await Task.Delay(3200);
        if (id != demoGeneration) return;
        Play("A",Mood.Done);
        Play("B",Mood.Helper);
        await Task.Delay(3900);
        if (id != demoGeneration) return;
        Play("B",Mood.Done);
    }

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
