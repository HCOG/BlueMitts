using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace BlueMitts;

sealed class Gallery : Window
{
    const int PageSize = 3;
    static readonly Mood[] Moods = Enum.GetValues<Mood>();
    static readonly IBrush Ink = Brush.Parse("#1B3042"), Muted = Brush.Parse("#556B80"), Teal = Brush.Parse("#006F61");
    readonly Image[] images = new Image[Moods.Length];
    readonly List<Bitmap> portraits = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Func<Skin,Atlas?,Atlas> apply;
    readonly StackPanel choices = Row();
    readonly TextBlock summary = Text("", 18, true);
    readonly Button prev, next, remove, pause;
    Skin selected;
    Atlas atlas;
    Skin[] library = [];
    int page;

    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };

    static TextBlock Text(string text, int size, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = bold ? Ink : Muted, VerticalAlignment = VerticalAlignment.Center
    };

    static Button Button(string title, Action action)
    {
        var button = new Button
        {
            Content = title, CornerRadius = new CornerRadius(8), Padding = new Thickness(14,8),
            Background = Brushes.White, Foreground = Ink, BorderBrush = Brush.Parse("#D9E3E9"),
            BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Click += (_,_) => action();
        return button;
    }

    static Grid Bar(Control left, params Control[] right)
    {
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var button in right) actions.Children.Add(button);
        return new Grid { Margin = new Thickness(6,0), Children = { left, actions } };
    }

    internal Gallery(Skin current, Atlas atlas, Func<Skin,Atlas?,Atlas> apply)
    {
        selected = current;
        this.atlas = atlas;
        this.apply = apply;
        Title = "BlueMitts · 宠物资源";
        Width = 976;
        Height = 672;
        MinWidth = 720;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush.Parse("#F3F7FA");
        remove = Button("移除副本", () => Run(() => Remove(selected)));
        prev = Button("上一页", () => { page--; ShowPage(); });
        next = Button("下一页", () => { page++; ShowPage(); });
        pause = Button("暂停预览", () => Play(!clock.IsRunning));
        var cards = new UniformGrid { Columns = 5, Rows = 2, Height = 412 };
        foreach (var mood in Moods) cards.Children.Add(Card(mood));
        var heading = new StackPanel { Spacing = 4, Children = { Text("宠物资源", 25, true),
            Text("点击切换桌宠，或拖入 ZIP、素材文件夹或 manifest.json", 13) } };
        Content = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = new StackPanel
            {
                Width = 920, Spacing = 14, Margin = new Thickness(28,20),
                Children =
                {
                    Bar(heading, remove, Button("导出 ZIP", () => Run(Export)), Button("导入资源包", () => Run(ChooseFile))),
                    Bar(choices, prev, next),
                    Bar(summary, Button("重新播放", () => { clock.Reset(); Play(true); }), pause),
                    cards
                }
            }
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var paths = e.DataTransfer.TryGetFiles()?.Take(2).ToArray();
            if (paths is [var item] && item.TryGetLocalPath() is string path) Run(() => Import(path));
            else _ = Program.Prompt("请一次拖入一个本地资源包。", owner:this);
            e.Handled = true;
        });
        timer.Tick += (_,_) => Draw();
        PropertyChanged += (_,e) =>
        {
            if (e.Property == WindowStateProperty)
                timer.IsEnabled = clock.IsRunning && WindowState != WindowState.Minimized;
        };
        Closed += (_,_) => { timer.Stop(); ClearChoices(); };
        Reload();
        Play(true);
    }

    void Reload(bool keepPage = false)
    {
        library = Skin.Available().ToArray();
        page = keepPage ? Math.Min(page, (library.Length - 1) / PageSize)
                        : Math.Max(0, Array.IndexOf(library, selected)) / PageSize;
        ShowPage();
        Draw();
    }

    void ClearChoices()
    {
        choices.Children.Clear();
        foreach (var image in portraits) image.Dispose();
        portraits.Clear();
    }

    void ShowPage()
    {
        ClearChoices();
        remove.IsVisible = selected.Local;
        summary.Text = $"{selected.Name}  ·  {Moods.Length} 种状态";
        prev.IsVisible = next.IsVisible = library.Length > PageSize;
        prev.IsEnabled = page > 0;
        next.IsEnabled = (page+1) * PageSize < library.Length;
        foreach (var skin in library.Skip(page * PageSize).Take(PageSize))
        {
            var active = selected == skin;
            var choice = Button(skin.Name, () =>
            {
                if (!active) Run(() => { Select(skin); return Task.CompletedTask; });
            });
            choice.Width = 228;
            choice.Padding = new Thickness(12,5);
            choice.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ToolTip.SetTip(choice, skin.Name + " · " + skin.Id + (skin.Local ? " · 右键可删除本地副本" : ""));
            if (skin.Local)
            {
                var delete = new MenuItem { Header = "删除本地副本…" };
                delete.Click += (_,_) => Run(() => Remove(skin));
                choice.ContextMenu = new ContextMenu { Items = { delete } };
            }
            var image = new Image { Width = 50, Height = 50 };
            try
            {
                using var other = active ? null : skin.OpenAtlas();
                var portrait = (other ?? atlas).Portrait(96);
                image.Source = portrait;
                portraits.Add(portrait);
            }
            catch (Exception e) when (Pack.Recoverable(e)) { ToolTip.SetTip(choice, e.Message); }
            var title = Text(skin.Name, 15, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Width = 136;
            var caption = Text((active ? "使用中 · " : "") + (skin.Local ? "本地导入" : "内置"), 12);
            var line = Row();
            line.Children.Add(image);
            line.Children.Add(new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, caption } });
            choice.Content = line;
            if (active)
            {
                choice.Background = Brush.Parse("#E2F6F0");
                choice.BorderBrush = title.Foreground = caption.Foreground = Teal;
            }
            choices.Children.Add(choice);
        }
    }

    Border Card(Mood mood)
    {
        var (hint, detail) = Pet.Hint(mood);
        int i = (int)mood;
        images[i] = new Image { Width = 122, Height = 122 };
        var title = Text(Pet.Captions[i], 16, true);
        var subtitle = Text(hint, 12);
        title.HorizontalAlignment = subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        var card = new Border
        {
            Background = Brushes.White, BorderBrush = Brush.Parse("#E0E8EF"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Margin = new Thickness(6),
            Child = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                Children = { images[i], title, subtitle } }
        };
        ToolTip.SetTip(card, detail);
        return card;
    }

    void Play(bool enabled)
    {
        if (enabled) clock.Start();
        else clock.Stop();
        timer.IsEnabled = enabled;
        pause.Content = enabled ? "暂停预览" : "继续预览";
        Draw();
    }

    void Draw()
    {
        long ms = clock.ElapsedMilliseconds;
        foreach (var mood in Moods)
        {
            var image = images[(int)mood];
            var frame = atlas.Get(mood,ms,preview:true);
            if (image.Source != frame) image.Source = frame;
        }
    }

    async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) when (Pack.Recoverable(e))
        {
            if (IsVisible) await Program.Prompt("资源操作未完成。\n" + e.Message, owner:this);
        }
    }

    void Select(Skin skin, Atlas? prepared = null)
    {
        atlas = apply(skin, prepared);
        selected = skin;
        clock.Reset();
        if (timer.IsEnabled) clock.Start();
        Reload();
    }

    async Task ChooseFile()
    {
        var items = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择 ZIP 资源包或 manifest.json",
            FileTypeFilter = [new FilePickerFileType("宠物资源包")
                { Patterns = ["*.zip","*.json"], AppleUniformTypeIdentifiers = ["public.zip-archive","public.json"] }]
        });
        if (items is [var file] && file.TryGetLocalPath() is string path) await Import(path);
    }

    async Task Import(string path)
    {
        var pack = Pack.Read(path);
        var skin = pack.Skin;
        bool replace = File.Exists(skin.FilePath);
        if (replace && !await Program.Prompt($"已有 ID 为 {skin.Id} 的本地资源包。\n用「{skin.Name}」覆盖它并立即使用吗？", "覆盖", this)) return;
        var prepared = pack.Decode();
        try { pack.Write(skin.FilePath, replace); }
        catch { prepared.Dispose(); throw; }
        Select(skin, prepared);
    }

    async Task Export()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出当前宠物", DefaultExtension = "zip", ShowOverwritePrompt = true,
            SuggestedFileName = (selected.Local ? "" : "my-") + selected.Id + ".zip",
            FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"], AppleUniformTypeIdentifiers = ["public.zip-archive"] }]
        });
        if (file?.TryGetLocalPath() is string path) Pack.Template(selected).Write(path, true);
    }

    async Task Remove(Skin target)
    {
        if (!target.Local || !await Program.Prompt(target.RemovalQuestion(selected), "删除", this)) return;
        target.DeleteCopy();
        if (target.Id == selected.Id) Select(Skin.All[0]);
        else Reload(keepPage:true);
    }
}
