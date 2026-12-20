using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace BlueMitts;

sealed partial class Program : Application
{
    readonly CancellationTokenSource shutdown = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    IClassicDesktopStyleApplicationLifetime desktop = null!;
    TrayIcon? tray;
    NativeMenuItem? pauseItem, demoItem, hookItem;
    Atlas atlas = null!;
    Skin selected = Skin.All[0];
    Gallery? gallery;
    bool configuring;

    [STAThread]
    public static int Main(string[] args)
    {
        // The short-lived hook process must never initialize a window or the tray.
        if (args.Contains("--hook")) { Bridge.Forward(); return 0; }
        bool test = args.Contains("--self-test");
        using var instance = new Mutex(true, test ? null : Bridge.MutexName("Desktop"), out bool first);
        if (!first)
        {
            try
            {
                Bridge.Send(new Signal(new string('0',20), "", Mood.Idle,
                    args.Contains("--gallery") ? "gallery" : "show", "", 0)).GetAwaiter().GetResult();
            }
            catch (Exception) { return 1; }
            return 0;
        }
        return AppBuilder.Configure<Program>().UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var args = desktop.Args ?? [];
        desktop.Exit += (_,_) =>
        {
            demoGeneration++;
            shutdown.Cancel();
            timer.Stop();
            tray?.Dispose();
            atlas.Dispose();
        };
        timer.Tick += (_,_) => Animate();
        if (args.Contains("--self-test"))
        {
            atlas = selected.OpenAtlas();
            Dispatcher.UIThread.Post(SelfTest);
        }
        else
        {
            (selected, atlas) = Skin.Load();
            tray = new TrayIcon { Menu = TrayMenu() };
            UpdateTray();
            TrayIcon.SetIcons(this, new TrayIcons { tray });
            tray.IsVisible = true;
            _ = Bridge.Listen(signal => Dispatcher.UIThread.Post(() => Receive(signal)), shutdown.Token);
            if (args.Contains("--gallery")) OpenGallery();
            else if (args.Contains("--demo") || (!args.Contains("--quiet") && !Hooks.Installed())) Demo();
        }
        base.OnFrameworkInitializationCompleted();
    }

    void UpdateTray()
    {
        if (tray == null) return;
        using var image = atlas.Portrait(32);
        tray.Icon = new WindowIcon(image);
        UpdateTip();
    }

    void UpdateTip()
    {
        if (tray != null) tray.ToolTipText = selected.Name + (hidden ? " · 已暂停，打开菜单恢复显示" : " · BlueMitts");
        if (pauseItem != null) pauseItem.Header = PauseText;
        if (demoItem != null) demoItem.IsEnabled = !hidden;
    }

    string PauseText => hidden ? "恢复显示" : "暂停显示";
    static string HookText => Hooks.Installed() ? "移除桌宠 Hooks…" : "连接 Cursor…";
    static readonly int[] Sizes = [112,146,188];

    void ResetLayout()
    {
        foreach (var pet in pets.Values) pet.Moved = false;
        Layout();
    }

    NativeMenu TrayMenu()
    {
        var menu = new NativeMenu();
        static NativeMenuItem Item(string title, Action action)
        {
            var item = new NativeMenuItem(title);
            item.Click += (_,_) => action();
            return item;
        }
        pauseItem = Item(PauseText, () => SetPaused(!hidden));
        demoItem = Item("播放双宠演示", Demo);
        hookItem = Item(HookText, Configure);
        var sizes = new NativeMenu();
        foreach (int pixels in Sizes)
            sizes.Items.Add(Item(pixels + " px", () => { size = pixels; Layout(); }));
        menu.Items.Add(Item("宠物资源…", OpenGallery));
        menu.Items.Add(pauseItem);
        menu.Items.Add(demoItem);
        menu.Items.Add(Item("恢复右下角排列", ResetLayout));
        menu.Items.Add(new NativeMenuItem("桌宠大小") { Menu = sizes });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem("Cursor 集成") { Menu = new NativeMenu { Items = { hookItem } } });
        menu.Items.Add(Item("退出", () => desktop.Shutdown()));
        menu.NeedsUpdate += (_,_) => hookItem.Header = HookText;
        return menu;
    }

    ContextMenu PetMenu()
    {
        var menu = new ContextMenu();
        void Add(string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_,_) => action();
            menu.Items.Add(item);
        }
        Add("宠物资源…", OpenGallery);
        Add("暂停显示", () => SetPaused(true));
        Add("播放双宠演示", Demo);
        Add("恢复右下角排列", ResetLayout);
        var sizes = new MenuItem { Header = "桌宠大小" };
        foreach (int pixels in Sizes)
        {
            var item = new MenuItem { Header = pixels + " px" };
            item.Click += (_,_) => { size = pixels; Layout(); };
            sizes.Items.Add(item);
        }
        menu.Items.Add(sizes);
        Add("Cursor 集成…", Configure);
        Add("退出", () => desktop.Shutdown());
        return menu;
    }

    Atlas ApplySkin(Skin skin, Atlas? prepared = null)
    {
        if (selected == skin && prepared == null) return atlas;
        var next = prepared ?? skin.OpenAtlas();
        try { skin.Save(); }
        catch { next.Dispose(); throw; }
        var old = atlas;
        selected = skin;
        atlas = next;
        foreach (var pet in pets.Values) pet.SetAtlas(atlas);
        UpdateInterval();
        UpdateTray();
        old.Dispose();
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

    internal static Task<bool> Prompt(string message, string? confirm = null, Window? owner = null)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new Window
        {
            Title = "BlueMitts", Width = 430, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        bool accepted = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        var back = new Button { Content = confirm == null ? "知道了" : "取消", IsCancel = true };
        back.Click += (_,_) => dialog.Close();
        buttons.Children.Add(back);
        if (confirm != null)
        {
            var ok = new Button { Content = confirm };
            ok.Click += (_,_) => { accepted = true; dialog.Close(); };
            buttons.Children.Add(ok);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 24,
            Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, buttons }
        };
        dialog.Closed += (_,_) => result.TrySetResult(accepted);
        if (owner == null) dialog.Show();
        else _ = dialog.ShowDialog(owner);
        dialog.Activate();
        return result.Task;
    }

    async void Configure()
    {
        if (configuring) return;
        configuring = true;
        try
        {
            bool enable = !Hooks.Installed();
            string detail = enable
                ? "为当前用户的所有本地 Cursor 项目添加桌宠事件。仅向本机桌宠传递临时标识和动画事件。"
                : "从当前用户的 Cursor 配置中移除本路径注册的桌宠事件。";
            if (!await Prompt(detail + "\n\n" + Hooks.FilePath, enable ? "连接 Cursor" : "移除 Hooks")) return;
            Hooks.Set(enable, Hooks.FilePath);
            if (hookItem != null) hookItem.Header = HookText;
            await Prompt(enable ? "已连接。请在 Cursor 开始一轮新对话。" : "已断开 Cursor。");
        }
        catch (Exception e) when (Pack.Recoverable(e)) { await Prompt("配置未完成，请检查 hooks.json 和写入权限。\n" + e.Message); }
        finally { configuring = false; }
    }

    Pet CreatePet(int index, bool demo) => new(atlas, index, demo, PetMenu());

    void Layout()
    {
        int i = 0;
        foreach (var pet in pets.Values)
        {
            pet.SetSize(size);
            if (pet.Moved || pet.Screens.Primary is not { } screen) continue;
            var area = screen.WorkingArea;
            int Px(double value) => (int)Math.Round(value * screen.Scaling);
            int columns = Math.Max(1, (area.Width - Px(24)) / Px(pet.Width + 4));
            pet.Position = new PixelPoint(
                area.Right - Px(16 + pet.Width + (i % columns) * (pet.Width + 4)),
                Math.Max(area.Y, area.Bottom - Px(14 + pet.Height + (i / columns) * (pet.Height + 6))));
            i++;
        }
    }
}
