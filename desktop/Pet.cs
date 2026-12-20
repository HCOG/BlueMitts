using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace BlueMitts;

sealed partial class Atlas : IDisposable
{
    readonly Bitmap sheet;
    readonly CroppedBitmap[,] sprites;

    public static Stream Open(string name) =>
        typeof(Atlas).Assembly.GetManifestResourceStream("Assets." + name)
        ?? throw new InvalidDataException("缺少内置资源 " + name);

    static Bitmap Load(string id)
    {
        using var stream = Open(id + ".png");
        return new Bitmap(stream);
    }

    public Atlas(string id) : this(Load(id), ReadManifest(id)) { }

    Atlas(Bitmap image, (int size, int frames, int[] fps) manifest)
    {
        sheet = image;
        (int size, frames, fps) = manifest;
        if (sheet.PixelSize != new PixelSize(size * frames, size * fps.Length))
        {
            sheet.Dispose();
            throw new InvalidDataException("图像尺寸或帧数不正确。");
        }
        sprites = new CroppedBitmap[fps.Length, frames];
        for (int row = 0; row < fps.Length; row++)
            for (int i = 0; i < frames; i++)
                sprites[row,i] = new CroppedBitmap(sheet, new PixelRect(i * size, row * size, size, size));
    }

    internal static Atlas FromPng(Stream stream, int size, int frames, int[] fps) =>
        new(new Bitmap(stream), (size, frames, fps));

    public CroppedBitmap Get(Mood mood, long elapsed, bool preview = false) =>
        sprites[(int)mood, FrameIndex(mood, elapsed, preview)];

    internal RenderTargetBitmap Portrait(int pixels)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(pixels,pixels));
        using var context = bitmap.CreateDrawingContext();
        context.DrawImage(sprites[0,0], new Rect(0,0,pixels,pixels));
        return bitmap;
    }

    public void Dispose() => sheet.Dispose();
}

sealed partial class Pet : Window
{
    readonly Image sprite = new() { Stretch = Stretch.Uniform };
    readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeight.SemiBold };
    readonly TextBlock number = new() { FontSize = 12, FontWeight = FontWeight.Bold, Margin = new Thickness(0,0,6,0) };

    internal Pet(Atlas atlas, int index, bool demo, ContextMenu menu)
    {
        this.atlas = atlas;
        this.index = index;
        this.demo = demo;
        Title = $"BlueMitts {index}";
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        RenderOptions.SetBitmapInterpolationMode(sprite, BitmapInterpolationMode.HighQuality);
        var tag = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(239,33,43,64)),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(11,4,11,5),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { number, label } }
        };
        Content = new StackPanel { Children = { sprite, tag }, ContextMenu = menu };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            Moved = true;
            BeginMoveDrag(e);
        };
        SetSize(146);
        Change(Mood.Busy);
    }

    public void SetSize(int size)
    {
        Width = Math.Max(160,size);
        Height = size + 32;
        sprite.Width = sprite.Height = size;
    }

    void SetCaption() => number.Foreground = Brush.Parse(colors[(int)mood]);
}
