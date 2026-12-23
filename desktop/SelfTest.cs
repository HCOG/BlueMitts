using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace BlueMitts;

sealed partial class Program
{
    // Exercise the actual desktop backend without registering a tray, replacing the
    // user's Hooks or contacting another copy of BlueMitts.
    async void SelfTest()
    {
        int code = 1;
        try
        {
            using var folder = new TempFolder();
            TestPacksAndHooks(folder.Path);
            await TestBridge();
            TestWindows();
            Console.WriteLine("BlueMitts desktop checks passed.");
            code = 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
        desktop.Shutdown(code);
    }

    sealed class TempFolder : IDisposable
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("bluemitts-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }

    static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    static void TestPacksAndHooks(string temp)
    {
        foreach (var skin in Skin.All)
        {
            var zip = Path.Combine(temp, skin.Id + ".zip");
            Pack.Template(skin).Write(zip, false);
            using var decoded = Pack.Read(zip).Decode();
            using var builtIn = skin.OpenAtlas();
            foreach (var mood in Enum.GetValues<Mood>())
            {
                Check(decoded.Duration(mood) == builtIn.Duration(mood), "Timing " + skin.Id);
                Check(decoded.Get(mood,0).Size == builtIn.Get(mood,0).Size, "Dimensions " + skin.Id);
                Check(decoded.Get(mood,0) != decoded.Get(mood,200), "Animation " + skin.Id);
            }
            using var portrait = decoded.Portrait(32);
            _ = new WindowIcon(portrait);
        }

        Check(Hooks.BuildCommand("/a b/c'd", false) == "'/a b/c'\\''d' --hook", "Shell quoting");
        Check(Hooks.BuildCommand(@"C:\a b\c'd", true) == @"& 'C:\a b\c''d' --hook", "PowerShell quoting");
        string path = Path.Combine(temp, "hooks.json");
        File.WriteAllText(path, """{"version":1,"hooks":{"stop":[{"command":"other"}]}}""");
        Hooks.Set(true, path);
        Hooks.Set(true, path);
        JsonObject Read() => JsonNode.Parse(File.ReadAllText(path))!["hooks"]!.AsObject();
        var rules = Read();
        Check(Hooks.Events.All(name => rules[name]!.AsArray().Count == (name == "stop" ? 2 : 1)), "Hook registration");
        Hooks.Set(false, path);
        Check(Read().Count == 1 && Read()["stop"]![0]!["command"]!.ToString() == "other", "Hook removal");
    }

    static async Task TestBridge()
    {
        string endpoint = "bmt-" + Guid.NewGuid().ToString("N")[..12];
        using var timeout = new CancellationTokenSource(4000);
        var received = new TaskCompletionSource<Signal>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listening = Bridge.Listen(s => received.TrySetResult(s), timeout.Token, endpoint);
        var signal = new Signal(new string('A',20),"",Mood.Write,"preToolUse","",Environment.TickCount64);
        await Bridge.Send(signal, endpoint);
        Check(await received.Task.WaitAsync(timeout.Token) == signal, "Local IPC");
        timeout.Cancel();
        await listening;
    }

    void TestWindows()
    {
        _ = TrayMenu();
        var view = new Gallery(selected, atlas, (_,_) => throw new InvalidOperationException());
        view.ShowActivated = false;
        view.WindowStartupLocation = WindowStartupLocation.Manual;
        view.Position = new PixelPoint(-8000,-8000);
        view.Show();
        using (var preview = new RenderTargetBitmap(new PixelSize(976,672)))
        {
            preview.Render(view);
            if (desktop.Args!.Contains("--snapshot"))
            {
                using var output = File.Open("BlueMitts-preview.png", FileMode.CreateNew, FileAccess.Write);
                preview.Save(output);
            }
        }
        view.Close();
        void Event(string id, Mood mood = Mood.Busy, string kind = "beforeSubmitPrompt") =>
            Receive(new Signal(id,id,mood,kind,"",Environment.TickCount64));
        Event("A");
        var first = pets["A"];
        Event("B",Mood.Shell,"preToolUse");
        Check(pets.Count == 2 && first.IsVisible && pets["B"].IsVisible, "Two conversations");
        Check(first.Index == 1 && pets["B"].Index == 2, "Start numbering at one");
        Event("B",Mood.Done,"stop");
        Event("overlap");
        Check(pets["overlap"].Index == 3, "Reserve numbers until the fade completes");
        Event("overlap",Mood.Cancel,"stop");
        Animate(Pet.Now + 3400);
        Check(pets.Count == 1 && pets["A"] == first, "Close only the finished pet");
        for (int i = 0; i < 4; i++)
        {
            string chat = "short" + i;
            Event(chat);
            Check(pets[chat].Index == 2 && first.Index == 1, "Recycle the lowest available number");
            Event(chat,Mood.Done,"stop");
            Animate(Pet.Now + 3400);
        }
        Event("A",Mood.Done,"stop");
        Animate(Pet.Now + 3400);
        Check(pets[Standby] == first && !first.IsEnding, "Keep one idle pet");
        SetPaused(true);
        Event("C");
        Check(pets["C"] == first && !first.IsVisible, "Reuse while paused");
        Event("C",Mood.Error,"stop");
        SetPaused(false);
        Check(pets[Standby] == first && first.IsVisible, "Restore standby");
        Event("D");
        Event("E");
        var second = pets["E"];
        Event("D",Mood.Done,"stop");
        Animate(Pet.Now + 3400);
        Check(second.Index == 2, "Keep an active conversation's number");
        Event("F");
        Check(pets["F"].Index == 1, "Fill the gap below a running pet");
        Event("F",Mood.Done,"stop");
        Event("E",Mood.Done,"stop");
        Animate(Pet.Now + 3400);
        Check(pets[Standby] == second && second.Index == 1, "Last finisher returns to one");
        Demo();
        Check(!second.IsVisible && pets["demoA"].Index == 1 && pets["demoB"].Index == 2, "Ignore hidden standby in demo");
        StopDemo();
        second.Close();
        Animate();
        Check(pets.Count == 0 && !timer.IsEnabled, "Release windows and timer");
    }
}
