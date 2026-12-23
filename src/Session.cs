using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BlueMitts;

// Shared by both desktops. The host supplies its timer, window factory, layout and menus.
sealed partial class Program
{
    readonly Dictionary<string,Pet> pets = new();
    // Only an actual end event (or the old 30-minute timeout) frees a pet for reuse.
    const string Standby = "standby";
    Pet? lastFinishing;
    readonly Dictionary<(string,string),long> ended = new();
    int size = 146;
    bool hidden;
    int demoGeneration;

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

    // Fading windows still occupy their numbers. A hidden standby never competes
    // with a demo and is removed from the dictionary before a real task starts.
    int NextIndex()
    {
        var used = pets.Where(pair => pair.Key != Standby).Select(pair => pair.Value.Index).ToHashSet();
        int index = 1;
        while (used.Contains(index)) index++;
        return index;
    }

    void Forget(Pet pet)
    {
        var key = pets.FirstOrDefault(pair => pair.Value == pet).Key;
        if (key != null) pets.Remove(key);
        if (lastFinishing == pet) lastFinishing = null;
        // When several endings are processed together, standby may be created
        // before the old #1 closes. Do not renumber an in-progress conversation.
        if (pets.Count == 1 && pets.TryGetValue(Standby, out var idle)) idle.SetIndex(1);
    }

    void KeepIdle(Pet pet)
    {
        Forget(pet);
        pet.Rest(NextIndex());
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
                pet.Rest(NextIndex());
                pet.Change(Mood.Busy);
            }
            else
            {
                var created = CreatePet(NextIndex(), demo);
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
}
