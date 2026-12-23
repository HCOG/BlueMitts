using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BlueMitts;

public partial class Gallery : Window
{
    static readonly Mood[] Moods = Enum.GetValues<Mood>();
    readonly Image[] images = new Image[Moods.Length];
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Func<Skin,Atlas?,Atlas> apply;
    Skin selected;
    Atlas atlas;

    internal Gallery(Skin current, Atlas atlas, Func<Skin,Atlas?,Atlas> apply)
    {
        selected = current;
        this.atlas = atlas;
        this.apply = apply;
        InitializeComponent();
        ReloadChoices();
        foreach (var mood in Moods) AddCard(mood);
        RefreshPreview();
        timer.Tick += (_,_) => Draw();
        StateChanged += (_,_) => timer.IsEnabled = clock.IsRunning && WindowState != WindowState.Minimized;
        Closed += (_,_) => timer.Stop();
        timer.Start();
    }

    Skin[] library = [];
    int page;
    const int PageSize = 3;
    void ReloadChoices(bool keepPage = false)
    {
        library = Skin.Available().ToArray();
        page = keepPage ? Math.Min(page, (library.Length - 1) / PageSize)
                        : Math.Max(0, Array.IndexOf(library, selected)) / PageSize;
        ShowPage();
    }

    void PreviousPage(object sender, RoutedEventArgs e) { page--; ShowPage(); }
    void NextPage(object sender, RoutedEventArgs e) { page++; ShowPage(); }

    void ShowPage()
    {
        Choices.Children.Clear();
        Prev.Visibility = Next.Visibility = library.Length > PageSize ? Visibility.Visible : Visibility.Collapsed;
        Prev.IsEnabled = page > 0;
        Next.IsEnabled = (page+1)*PageSize < library.Length;
        Choices.Columns = Math.Min(library.Length, PageSize);
        foreach (var skin in library.Skip(page*PageSize).Take(PageSize))
        {
            BitmapSource? portrait = null;
            try
            {
                if (skin == selected) portrait = atlas.Portrait();
                else if (skin.Local) portrait = skin.OpenAtlas().Portrait();
                else
                {
                    using var icon = Atlas.Open(skin.Id + ".ico");
                    portrait = BitmapDecoder.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
                        .Frames.MaxBy(frame => frame.PixelWidth);
                }
            }
            catch (Exception e) when (Pack.Recoverable(e)) { /* Show the error if selected. */ }
            var content = new DockPanel();
            content.Children.Add(new Image { Width = 62, Height = 62, Source = portrait });
            var labels = new StackPanel { Margin = new Thickness(9,0,0,0), VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = skin.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 16, FontWeight = FontWeights.SemiBold });
            labels.Children.Add(new TextBlock { Text = skin.Local ? skin.Id : "内置", TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Color.FromRgb(91,110,134)), FontSize = 12, Margin = new Thickness(0,4,0,0) });
            content.Children.Add(labels);
            var choice = new RadioButton { Content = content, IsChecked = skin == selected, Tag = skin,
                ToolTip = skin.Name + " · " + skin.Id };
            if (skin.Local)
            {
                var delete = new MenuItem { Header = "删除本地副本…" };
                delete.Click += (_,_) => ConfirmRemoval(skin);
                choice.ContextMenu = new ContextMenu { Items = { delete } };
                choice.ToolTip += " · 右键可删除本地副本";
            }
            System.Windows.Automation.AutomationProperties.SetName(choice, skin.Name);
            choice.Checked += (_,_) => SelectSkin(skin);
            Choices.Children.Add(choice);
        }
    }

    void ImportPack(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog {
            Title = "选择 ZIP 资源包或素材文件夹中的 manifest.json",
            Filter = "宠物资源包 (*.zip;manifest.json)|*.zip;manifest.json|所有文件|*.*" };
        if (picker.ShowDialog(this) == true) Import(picker.FileName);
    }

    void PackDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void DropPack(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length == 1) Import(paths[0]);
        else MessageBox.Show(this, "请一次拖入一个 ZIP、素材文件夹或 manifest.json。", "宠物资源");
    }

    void Import(string path)
    {
        try
        {
            var pack = Pack.Read(path);
            var next = pack.Decode();
            var skin = pack.Skin;
            bool replace = File.Exists(skin.FilePath);
            if (replace && MessageBox.Show(this, $"已有 ID 为 {skin.Id} 的本地资源包。\n用「{skin.Name}」覆盖它并立即使用吗？",
                "更新资源包", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            pack.Write(skin.FilePath, replace);
            ActivateSkin(skin, next);
            ReloadChoices();
        }
        catch (Exception e) when (Pack.Recoverable(e))
        {
            MessageBox.Show(this, "无法导入或应用资源包。\n" + e.Message, "宠物资源", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void ExportPack(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "导出当前宠物", DefaultExt = ".zip",
            Filter = "ZIP 资源包|*.zip", FileName = (selected.Local ? "" : "my-") + selected.Id + ".zip" };
        if (dialog.ShowDialog(this) != true) return;
        try { Pack.Template(selected).Write(dialog.FileName, true); }
        catch (Exception ex) when (Pack.Recoverable(ex))
        {
            MessageBox.Show(this, "导出失败。\n" + ex.Message, "宠物资源", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void RemovePack(object sender, RoutedEventArgs e) => ConfirmRemoval(selected);

    void ConfirmRemoval(Skin target)
    {
        if (!target.Local || MessageBox.Show(this, target.RemovalQuestion(selected),
            "删除资源包", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            target.DeleteCopy();
            bool active = target.Id == selected.Id;
            if (active) ActivateSkin(Skin.All[0]);
            ReloadChoices(keepPage: !active);
        }
        catch (Exception ex) when (Pack.Recoverable(ex))
        {
            MessageBox.Show(this, "资源操作未完成。\n" + ex.Message, "宠物资源", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void ActivateSkin(Skin skin, Atlas? next = null)
    {
        atlas = apply(skin, next);
        selected = skin;
        clock.Reset();
        if (timer.IsEnabled) clock.Start();
        RefreshPreview();
    }

    void SelectSkin(Skin skin)
    {
        if (selected == skin) return;
        try
        {
            ActivateSkin(skin);
        }
        catch (Exception e) when (Pack.Recoverable(e))
        {
            foreach (RadioButton choice in Choices.Children) choice.IsChecked = selected.Equals(choice.Tag);
            MessageBox.Show(this, "切换失败，已保留原来的桌宠。\n" + e.Message, "宠物资源", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void AddCard(Mood mood)
    {
        var (hint, detail) = Pet.Hint(mood);
        int i = (int)mood;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        images[i] = new Image { Width = 122, Height = 122 };
        panel.Children.Add(images[i]);
        panel.Children.Add(new TextBlock { Text = Pet.Captions[i], FontSize = 16, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0,4,0,3) });
        panel.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextAlignment = TextAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(91,110,134)) });
        Cards.Children.Add(new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(226,232,240)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Margin = new Thickness(6),
            Child = panel, ToolTip = detail });
    }

    void RefreshPreview()
    {
        RemoveButton.Visibility = selected.Local ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = $"{selected.Name}  ·  {Moods.Length} 种状态";
        Draw();
    }

    void Draw()
    {
        long ms = clock.ElapsedMilliseconds;
        foreach (var mood in Moods)
        {
            var image = images[(int)mood];
            var frame = atlas.Get(mood, ms, preview:true);
            if (image.Source != frame) image.Source = frame;
        }
    }

    void TogglePreview(object sender, RoutedEventArgs e)
    {
        if (!clock.IsRunning) { StartPlayback(); return; }
        clock.Stop();
        timer.Stop();
        PlayLabel.Text = "继续预览";
        PlayIcon.Data = Geometry.Parse("M0 0 L11 6 L0 12 Z");
    }

    void Replay(object sender, RoutedEventArgs e)
    {
        clock.Reset();
        StartPlayback();
    }

    void StartPlayback()
    {
        clock.Start();
        timer.Start();
        PlayLabel.Text = "暂停预览";
        PlayIcon.Data = Geometry.Parse("M0 0 H4 V12 H0 Z M7 0 H11 V12 H7 Z");
        Draw();
    }
}
