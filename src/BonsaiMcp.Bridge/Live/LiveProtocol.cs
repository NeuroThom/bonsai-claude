namespace BonsaiMcp.Bridge.Live;

/// <summary>
/// The contract shared by the live bridge server hosted inside the Bonsai editor and the clients
/// that call it from another process, the <c>bonsai-mcp</c> daemon above all. Every name here is
/// part of the wire format, so changing one breaks an editor and a daemon of different versions.
/// </summary>
public static class LiveProtocol
{
    /// <summary>
    /// The path the live tool server is served on, beside the Claude Code IDE protocol server that
    /// keeps the root path of the same listener.
    /// </summary>
    public const string RoutePath = "/tools";

    /// <summary>
    /// The revision of this contract. A client refuses an endpoint advertising another revision, so
    /// a mismatched editor and daemon fail with a clear message instead of a protocol error.
    /// </summary>
    public const int ProtocolVersion = 1;

    /// <summary>
    /// The directory holding one endpoint file per running editor, relative to
    /// <see cref="Environment.SpecialFolder.LocalApplicationData"/>, beside the catalogue cache this
    /// project already keeps there.
    /// </summary>
    public const string EndpointDirectoryName = @"bonsai-mcp\editors";

    /// <summary>
    /// The process name an endpoint file must belong to for its entry to count as live. A pid that
    /// died, or was recycled into any other process, reads as stale.
    /// </summary>
    public const string EditorProcessName = "Bonsai";

    /// <summary>The tool that returns the workflow the editor has open, unsaved edits included.</summary>
    public const string GetLiveWorkflowTool = "getLiveWorkflow";

    /// <summary>The tool that applies an edit to the workflow the editor has open.</summary>
    public const string EditWorkflowTool = "editWorkflow";

    /// <summary>
    /// The tool that asks the user to install a package into the environment of the editor, which
    /// then restarts. Its shapes are in <see cref="PackageInstallContract"/>.
    /// </summary>
    public const string InstallPackageTool = "installPackage";

    /// <summary>The JSON property names of the endpoint file an editor writes to advertise itself.</summary>
    public static class EndpointProperties
    {
        /// <summary>The process id of the editor, which is also the name of the endpoint file.</summary>
        public const string Pid = "pid";

        /// <summary>The loopback port the editor listens on.</summary>
        public const string Port = "port";

        /// <summary>The route the live tool server is served on, normally <see cref="RoutePath"/>.</summary>
        public const string Route = "route";

        /// <summary>The token a client must present to be accepted on that route.</summary>
        public const string AuthToken = "authToken";

        /// <summary>The revision of this contract the editor speaks.</summary>
        public const string ProtocolVersion = "protocolVersion";

        /// <summary>The full path of the workflow the editor has open, empty for an unsaved one.</summary>
        public const string FilePath = "filePath";

        /// <summary>The folders the editor reports as its workspace.</summary>
        public const string WorkspaceFolders = "workspaceFolders";

        /// <summary>The port of the Claude Code IDE lock file the same editor advertises.</summary>
        public const string LockPort = "lockPort";
    }
}
