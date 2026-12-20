using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BlueMitts;

sealed class Atlas
{
    readonly BitmapSource[,] sprites;
    readonly int[] fps;
    readonly int frames;
    internal int Duration(Mood mood) => (frames*1000 + fps[(int)mood]-1)/fps[(int)mood];
    internal int UntilNextFrame(Mood mood, long elapsed)
    {
        int rate = fps[(int)mood];
        return (int)((1000 - elapsed*rate%1000 + rate-1)/rate);
    }
    public static Stream Open(string name) =>
        Application.GetResourceStream(new Uri("/BlueMitts;component/Assets/" + name, UriKind.Relative)).Stream;

    public Atlas(string id)
    {
        using var data = Open(id + ".json");
        using var metadata = JsonDocument.Parse(data);
        var json = metadata.RootElement;
        int size = json.GetProperty("size").GetInt32();
        foreach (Mood mood in Enum.GetValues<Mood>())
            if (!string.Equals(json.GetProperty("actions")[(int)mood].GetString(), mood.ToString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置动作表的顺序与程序不一致。");
        frames = json.GetProperty("frames").GetInt32();
        fps = json.GetProperty("fps").Deserialize<int[]>()!;
        using var png = Open(id + ".png");
        var sheet = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        sprites = Slice(sheet, size, frames, fps.Length);
    }

    internal Atlas(BitmapSource sheet, int size, int frames, int[] fps)
    {
        this.frames = frames;
        this.fps = fps;
        sprites = Slice(sheet, size, frames, fps.Length);
    }

    static BitmapSource[,] Slice(BitmapSource sheet, int size, int frames, int rows)
    {
        var sprites = new BitmapSource[rows, frames];
        foreach (Mood mood in Enum.GetValues<Mood>())
        {
            int row = (int)mood;
            for (int i = 0; i < frames; i++)
            {
                var image = new CroppedBitmap(sheet, new Int32Rect(i*size, row*size, size, size));
                image.Freeze();
                sprites[row,i] = image;
            }
        }
        return sprites;
    }

    internal BitmapSource Portrait(int pixels = 96)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(sprites[0,0], new Rect(0,0,pixels,pixels));
        var image = new RenderTargetBitmap(pixels,pixels,96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    internal System.Drawing.Icon TrayIcon()
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Portrait(32)));
        using var png = new MemoryStream();
        encoder.Save(png);
        using var ico = new MemoryStream();
        using var writer = new BinaryWriter(ico);
        // ICONDIR and one 32-bit PNG entry, payload at byte 22.
        writer.Write(new byte[]{0,0,1,0,1,0,32,32,0,0,1,0,32,0});
        writer.Write((int)png.Length);
        writer.Write(22);
        png.WriteTo(ico);
        ico.Position = 0;
        using var icon = new System.Drawing.Icon(ico,32,32);
        return (System.Drawing.Icon)icon.Clone();
    }

    public BitmapSource Get(Mood mood, long elapsed, bool preview = false)
    {
        long i = elapsed * fps[(int)mood] / 1000;
        if (preview && mood >= Mood.Done) i %= frames + fps[(int)mood];
        return sprites[(int)mood, (int)(mood >= Mood.Done ? Math.Min(i,frames-1) : i%frames)];
    }
}

sealed class Pet : Window
{
    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    internal static long Now => clock.ElapsedMilliseconds + 1;
    internal int NextFrameIn(long now) => IsEnding && now-started >= 2800
        ? 15 : atlas.UntilNextFrame(mood, Math.Max(0,now-started));
    internal static readonly string[] Captions = ["空闲", "工作中", "查资料", "写代码", "运行命令", "调用 MCP", "子代理", "完成啦", "已取消", "出错了"];
    static readonly string[] colors = ["#BBCADD","#A7BCFF","#FFDA80","#6DE5BD","#77D4FF","#E1B6FF","#95EFD0","#93F2A9","#CCD4E4","#FF9785"];
    readonly Image sprite = new() { Stretch = Stretch.Uniform };
    readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
    readonly TextBlock number = new() { FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,6,0) };
    readonly Border tag;
    Atlas atlas;
    readonly int index;
    bool demo;
    long started;
    Mood mood;
    public bool IsEnding => mood >= Mood.Done;
    public string Turn = "";
    public long LastSeen;
    public long BusyAt;
    public string ActiveTool = "";
    public bool Moved;

    public Pet(Atlas atlas, int index, bool demo, Action showMenu)
    {
        this.atlas = atlas;
        this.index = index;
        this.demo = demo;
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
        Title = $"BlueMitts {index}";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var pill = new StackPanel { Orientation = Orientation.Horizontal };
        pill.Children.Add(number);
        pill.Children.Add(label);
        tag = new Border {
            Background = new SolidColorBrush(Color.FromArgb(239,33,43,64)),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(11,4,11,5),
            Child = pill, HorizontalAlignment = HorizontalAlignment.Center
        };
        var stack = new StackPanel();
        stack.Children.Add(sprite);
        stack.Children.Add(tag);
        Content = stack;
        MouseRightButtonUp += (_,e) => { e.Handled = true; showMenu(); };
        MouseLeftButtonDown += (_,_) =>
        {
            double x = Left, y = Top;
            DragMove();
            if (Math.Abs(Left-x)+Math.Abs(Top-y)>3) Moved = true;
        };
        SetSize(146);
        Change(Mood.Busy);
    }

    public void SetSize(int size)
    {
        Width = Math.Max(160,size);
        Height = size+32;
        sprite.Width = sprite.Height = size;
    }

    public void SetAtlas(Atlas selected)
    {
        atlas = selected;
        sprite.Source = atlas.Get(mood, Now-started);
    }

    public void Change(Mood next)
    {
        if (next == mood && started != 0) return;
        mood = next;
        BusyAt = 0;
        started = Now;
        Opacity = 1;
        number.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(colors[(int)mood])!;
        number.Text = (demo ? "演示 " : "") + "#" + index;
        label.Text = Captions[(int)mood];
        sprite.Source = atlas.Get(mood,0);
    }

    // Very short tool calls still get a readable animation.
    public void FinishTool()
    {
        ActiveTool = "";
        int minimum = mood == Mood.Shell ? Math.Clamp(atlas.Duration(mood),850,1800) : 850;
        BusyAt = Math.Max(Now+180, started+minimum);
    }

    public void Rest()
    {
        demo = false;
        Turn = ActiveTool = "";
        BusyAt = LastSeen = 0;
        Change(Mood.Idle);
    }

    public bool Tick(long now, bool standby = false, bool keep = false)
    {
        long elapsed = Math.Max(0, now-started);
        if (IsEnding)
        {
            if (elapsed >= 3300) return false;
            if (!keep && elapsed > 2800) Opacity = (3300-elapsed)/500.0;
        }
        else if (!standby)
        {
            if (now-LastSeen > 30*60*1000) return false;
            if (now-LastSeen > 90000 && mood != Mood.Idle) Change(Mood.Idle);
            else if (BusyAt > 0 && now >= BusyAt) Change(Mood.Busy);
        }
        if (IsVisible)
        {
            var frame = atlas.Get(mood, Math.Max(0,now-started));
            if (sprite.Source != frame) sprite.Source = frame;
        }
        return true;
    }
}
