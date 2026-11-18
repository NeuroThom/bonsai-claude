using System.Net;
using System.Net.Sockets;

namespace BonsaiMcp.Cli.Hosting;

/// <summary>
/// Reports the pieces of the environment the other commands depend on, so a user can see at a glance
/// why auto-detection or a tool is not working.
/// </summary>
static class DoctorCommand
{
    public static Task<int> RunAsync(string[] args)
    {
        var settings = Settings.Parse(args);

        Console.WriteLine($"lock directory   {settings.LockDirectory}  {(Directory.Exists(settings.LockDirectory) ? "exists" : "missing")}");
        Console.WriteLine($"ide port         {settings.Port}  {(IsPortFree(settings.Port) ? "free" : "in use")}");

        var globalBonsai = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bonsai", "Bonsai.exe");
        Console.WriteLine($"bonsai.exe       {globalBonsai}  {(File.Exists(globalBonsai) ? "found" : "missing")}");

        Console.WriteLine("editors          (detection not implemented yet)");
        return Task.FromResult(0);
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
