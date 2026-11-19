using System.Net;
using System.Net.Sockets;
using BonsaiMcp.Bridge.Live;
using BonsaiMcp.Editors;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>
/// Reports the pieces of the environment the other commands depend on, so a user can see at a glance
/// why auto-detection or a tool is not working.
/// </summary>
static class DoctorCommand
{
    /// <summary>Long enough for a loopback handshake, short enough that a dead editor does not hold up the report.</summary>
    static readonly TimeSpan BridgeTimeout = TimeSpan.FromSeconds(5);

    public static async Task<int> RunAsync(string[] args)
    {
        var settings = Settings.Parse(args);

        Console.WriteLine($"lock directory   {settings.LockDirectory}  {(Directory.Exists(settings.LockDirectory) ? "exists" : "missing")}");
        Console.WriteLine($"ide port         {settings.Port}  {(IsPortFree(settings.Port) ? "free" : "in use")}");

        var globalBonsai = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai.exe");
        Console.WriteLine($"bonsai.exe       {globalBonsai}  {(File.Exists(globalBonsai) ? "found" : "missing")}");

        var editors = EditorDetector.Snapshot();
        Console.WriteLine($"editors          {editors.Count} running");
        foreach (var editor in editors)
        {
            Console.WriteLine($"  pid {editor.Pid}  {editor.FilePath ?? editor.FileName ?? "(untitled)"}{(editor.IsDirty ? "  dirty" : "")}{(editor.IsRunning ? "  running" : "")}{(editor.IsActive ? "  active" : "")}");
        }

        await ReportBridgesAsync();
        return 0;
    }

    /// <summary>
    /// The live bridges on this machine, each one called once. This is how a user finds out why Claude
    /// cannot see the workflow they have open: no endpoint file means no plugin, and an endpoint that
    /// does not answer means the editor is wedged or was killed without cleaning up.
    /// </summary>
    static async Task ReportBridgesAsync()
    {
        var directory = BridgeEndpointFile.DefaultDirectory();
        Console.WriteLine($"bridge directory {directory}  {(Directory.Exists(directory) ? "exists" : "missing")}");

        var endpoints = BridgeEndpointFile.Enumerate();
        Console.WriteLine($"live bridges     {endpoints.Count} running");
        if (endpoints.Count == 0)
        {
            Console.WriteLine("  no running editor is offering the live bridge; open a workflow in the "
                + "Bonsai editor with its Claude Code panel loaded");
            return;
        }

        foreach (var endpoint in endpoints)
        {
            var client = new BridgeClient(endpoint, BridgeTimeout);
            string state;
            try
            {
                var tools = await client.ListToolsAsync();
                var names = tools.Select(tool => tool?["name"]?.GetValue<string>() ?? "?");
                state = "answers with " + string.Join(", ", names);
            }
            catch (BridgeClientException ex)
            {
                state = "not answering: " + ex.Message;
            }

            Console.WriteLine($"  pid {endpoint.Pid}  {client.Address}  protocol {endpoint.ProtocolVersion}"
                + $"  {(endpoint.FilePath.Length > 0 ? endpoint.FilePath : "(untitled)")}");
            Console.WriteLine($"    {state}");
        }
    }

    static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
