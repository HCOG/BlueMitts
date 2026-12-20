using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using BlueMitts;

static class Checks
{
    static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    [STAThread]
    static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string temp = Path.Combine(Path.GetTempPath(), "BlueMitts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Assert(Skin.All[0].Id == "naiwa", "Unexpected default");
            foreach (var skin in Skin.All)
            {
                var atlas = skin.OpenAtlas();
                using var icon = atlas.TrayIcon();
                int count = skin.Id == "naiwa" ? 32 : 24;
                foreach (Mood mood in Enum.GetValues<Mood>())
                {
                    int length = atlas.Duration(mood);
                    var frames = Enumerable.Range(0, length).Select(t => atlas.Get(mood,t)).Distinct().ToList();
                    Assert(frames.Count == count, $"Missing frames in {skin.Id}/{mood}");
                    Assert(atlas.Get(mood, length) == (mood >= Mood.Done ? frames.Last() : frames.First()), "Loop or hold");
                    Assert(atlas.Get(mood, length+1000, true) == frames.First() || mood < Mood.Done, "Preview loop");
                }
                var file = Path.Combine(temp, skin.Id + ".zip");
                Pack.Template(skin).Write(file,false);
                var restored = Pack.Read(file).Decode();
                Assert(restored.Duration(Mood.Read)==atlas.Duration(Mood.Read), "Export changed timing");
                Console.WriteLine($"{skin.Id}: 10 actions x {count} frames, export/import OK");
                if (skin.Id != "naiwa") continue;
                var pet = new Pet(atlas, 1, false, () => {});
                pet.Change(Mood.Shell);
                pet.FinishTool();
                Assert(pet.BusyAt - Pet.Now > 1450, "Fast commands cut the flip short");
                pet.Change(Mood.Write);
                Assert(pet.BusyAt == 0, "A new task should interrupt the flip");
                pet.Close();
            }
            using var doc = JsonDocument.Parse("""
                {"hook_event_name":"preToolUse","tool_name":"Shell","conversation_id":"demo-chat"}
                """);
            var signal = Signal.Parse(doc.RootElement);
            Assert(signal?.Mood == Mood.Shell && signal.Chat.Length == 20, "Shell mapping");
            var config = Path.Combine(temp,"hooks.json");
            File.WriteAllText(config,"""{"version":1,"hooks":{"stop":[{"command":"keep"}]}}""");
            Hooks.Set(true,config);
            Hooks.Set(true,config);
            using var installed = JsonDocument.Parse(File.ReadAllText(config));
            Assert(installed.RootElement.GetProperty("hooks").GetProperty("stop").GetArrayLength()==2,"Duplicate hook");
            Hooks.Set(false,config);
            using var removed = JsonDocument.Parse(File.ReadAllText(config));
            var stop = removed.RootElement.GetProperty("hooks").GetProperty("stop");
            Assert(stop.GetArrayLength()==1 && stop[0].GetProperty("command").GetString()=="keep","Lost other hooks");
            Console.WriteLine("Animation timing and isolated Hooks checks OK");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(temp)) File.Delete(file);
            Directory.Delete(temp);
            app.Shutdown();
        }
    }
}
