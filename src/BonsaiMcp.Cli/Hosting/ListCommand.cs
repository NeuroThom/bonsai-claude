using System.Text.Json;
using System.Text.Json.Serialization;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>Lists the running Bonsai editors; <c>--watch</c> keeps polling and prints the events.</summary>
static class ListCommand
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static async Task<int> RunAsync(string[] args)
    {
        var json = false;
        var watch = false;
        var windows = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--json": json = true; break;
                case "--watch": watch = true; break;
                case "--windows": windows = true; break;
                default: throw new ArgumentException($"unknown option '{arg}'");
            }
        }

        if (watch)
        {
            return await WatchAsync(json);
        }

        using var monitor = new EditorMonitor();
        var editors = monitor.Refresh();
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(editors, JsonOptions));
            return 0;
        }

        if (editors.Count == 0)
        {
            Console.WriteLine("no Bonsai editor is running");
            return 0;
        }

        foreach (var editor in editors)
        {
            Print(editor, windows);
        }

        return 0;
    }

    static async Task<int> WatchAsync(bool json)
    {
        using var monitor = new EditorMonitor();
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        void Report(string kind, EditorInfo? editor)
        {
            var stamp = DateTime.Now.ToString("HH:mm:ss");
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { time = stamp, @event = kind, editor }, JsonOptions));
            }
            else
            {
                Console.WriteLine($"{stamp} {kind,-7} {Describe(editor)}");
            }
        }

        monitor.Opened += e => Report("opened", e);
        monitor.Closed += e => Report("closed", e);
        monitor.Changed += e => Report("changed", e);
        monitor.ActiveChanged += e => Report("active", e);
        monitor.Start();
        if (!json)
        {
            Console.Error.WriteLine("watching Bonsai editors every second; Ctrl+C to stop");
        }

        try
        {
            await Task.Delay(Timeout.Infinite, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
        }

        return 0;
    }

    static void Print(EditorInfo editor, bool windows)
    {
        Console.WriteLine($"pid {editor.Pid,-7} {Describe(editor)}");
        Console.WriteLine($"  path      {editor.FilePath ?? "(unknown)"}");
        Console.WriteLine($"  directory {editor.Directory ?? "(unknown)"}");
        Console.WriteLine($"  project   {editor.ProjectRoot ?? "(none)"}");
        Console.WriteLine($"  git       {editor.GitRoot ?? "(none)"}");
        Console.WriteLine($"  exe       {editor.BonsaiExe ?? "(unknown)"}");
        if (windows)
        {
            foreach (var window in WindowEnumerator.GetWindows(editor.Pid))
            {
                Console.WriteLine($"  window    0x{window.Handle:X} {(window.IsOwned ? "owned" : "top")}  \"{window.Title}\"");
            }
        }
    }

    static string Describe(EditorInfo? editor)
    {
        if (editor == null)
        {
            return "(none)";
        }

        var flags = new List<string>();
        if (editor.IsDirty) flags.Add("dirty");
        if (editor.IsRunning) flags.Add("running");
        if (editor.IsActive) flags.Add("active");
        var name = editor.FileName ?? "(untitled)";
        return flags.Count == 0 ? name : $"{name}  [{string.Join(", ", flags)}]";
    }
}
