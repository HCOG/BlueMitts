using System;
using System.IO;
using System.Text.Json;

namespace BlueMitts;

sealed partial class Atlas
{
    internal static (int size, int frames, int[] fps) ReadManifest(string id)
    {
        using var data = Open(id + ".json");
        using var metadata = JsonDocument.Parse(data);
        var json = metadata.RootElement;
        foreach (Mood mood in Enum.GetValues<Mood>())
            if (!string.Equals(json.GetProperty("actions")[(int)mood].GetString(), mood.ToString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置动作表的顺序与程序不一致。");
        return (json.GetProperty("size").GetInt32(), json.GetProperty("frames").GetInt32(),
            json.GetProperty("fps").Deserialize<int[]>()!);
    }

    readonly int[] fps;
    readonly int frames;
    internal int Duration(Mood mood) => (frames*1000 + fps[(int)mood]-1)/fps[(int)mood];
    internal int UntilNextFrame(Mood mood, long elapsed)
    {
        int rate = fps[(int)mood];
        return (int)((1000 - elapsed*rate%1000 + rate-1)/rate);
    }
    internal int FrameIndex(Mood mood, long elapsed, bool preview = false)
    {
        long i = elapsed * fps[(int)mood] / 1000;
        if (preview && mood >= Mood.Done) i %= frames + fps[(int)mood];
        return (int)(mood >= Mood.Done ? Math.Min(i,frames-1) : i%frames);
    }
}

sealed partial class Pet
{
    internal static (string,string) Hint(Mood mood) => mood switch
        {
            Mood.Idle => ("收工待命 · 90 秒无事件", "最后一只桌宠收工后待命，或当前对话超过 90 秒未收到 Cursor 事件"),
            Mood.Busy => ("提交指令 · 工具返回", "beforeSubmitPrompt、postToolUse、postToolUseFailure、subagentStop 或其他工具"),
            Mood.Read => ("Read · Grep · WebSearch", "preToolUse · Read、Grep、Glob、SemanticSearch、WebSearch、WebFetch、ReadFile"),
            Mood.Write => ("Write · Edit · 文件修改", "preToolUse · Write、Edit、Delete、EditNotebook、StrReplace、ApplyPatch，或 afterFileEdit"),
            Mood.Shell => ("Shell · Bash", "preToolUse · Shell、Bash"),
            Mood.Mcp => ("外部工具", "preToolUse · 名称以 MCP 开头的工具"),
            Mood.Helper => ("Task · subagentStart", "subagentStart 或 preToolUse · Task"),
            Mood.Done => ("stop · completed", "stop · completed"),
            Mood.Cancel => ("aborted · sessionEnd", "stop · aborted 等，或 sessionEnd"),
            Mood.Error => ("stop · error", "stop · error"),
            _ => throw new ArgumentOutOfRangeException(nameof(mood))
        };

    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    internal static long Now => clock.ElapsedMilliseconds + 1;
    internal int NextFrameIn(long now) => IsEnding && now-started >= 2800
        ? 15 : atlas.UntilNextFrame(mood, Math.Max(0,now-started));
    internal static readonly string[] Captions = ["空闲", "工作中", "查资料", "写代码", "运行命令", "调用 MCP", "子代理", "完成啦", "已取消", "出错了"];
    static readonly string[] colors = ["#BBCADD","#A7BCFF","#FFDA80","#6DE5BD","#77D4FF","#E1B6FF","#95EFD0","#93F2A9","#CCD4E4","#FF9785"];
    Atlas atlas;
    internal int Index { get; private set; }
    long started;
    Mood mood;
    public bool IsEnding => mood >= Mood.Done;
    public string Turn = "";
    public long LastSeen;
    public long BusyAt;
    public string ActiveTool = "";
    public bool Moved;

    internal void SetIndex(int index, bool demo = false)
    {
        Index = index;
        Title = $"BlueMitts {index}";
        number.Text = (demo ? "演示 " : "") + "#" + index;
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
        SetCaption();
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

    public void Rest(int index)
    {
        SetIndex(index);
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
