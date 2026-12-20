using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BlueMitts;

sealed partial class Atlas
{
    readonly BitmapSource[,] sprites;
    public static Stream Open(string name) =>
        Application.GetResourceStream(new Uri("/BlueMitts;component/Assets/" + name, UriKind.Relative)).Stream;

    public Atlas(string id)
    {
        (int size, frames, fps) = ReadManifest(id);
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

    public BitmapSource Get(Mood mood, long elapsed, bool preview = false) =>
        sprites[(int)mood, FrameIndex(mood, elapsed, preview)];

    internal static Atlas FromPng(Stream stream, int size, int frames, int[] fps)
    {
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var sheet = decoder.Frames[0];
        if (sheet.PixelWidth != size * frames || sheet.PixelHeight != size * fps.Length || decoder.Frames.Count != 1)
            throw new InvalidDataException("图像尺寸或帧数不正确。");
        return new Atlas(sheet, size, frames, fps);
    }
}

sealed partial class Pet : Window
{
    readonly Image sprite = new() { Stretch = Stretch.Uniform };
    readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
    readonly TextBlock number = new() { FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,6,0) };
    readonly Border tag;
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

    void SetCaption() =>
        number.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(colors[(int)mood])!;
}
