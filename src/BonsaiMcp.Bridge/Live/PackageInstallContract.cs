namespace BonsaiMcp.Bridge.Live;

/// <summary>
/// The request and response shapes of <see cref="LiveProtocol.InstallPackageTool"/>, shared by the
/// server hosted inside the Bonsai editor and the <c>bonsai-mcp</c> daemon that calls it. Every name
/// here is part of the wire format.
/// </summary>
/// <remarks>
/// The editor answers with one JSON object whose <see cref="Result.Status"/> says what happened. A
/// package that was not found, is already installed or needs a licence accepted, and an editor busy
/// with another install, is an ordinary answer with its own status, because the caller words each one
/// differently. An invalid package id or version, a package source that cannot be reached, an editor
/// started without its bootstrapper, or an editor too old to install anything is a tool error.
/// </remarks>
public static class PackageInstallContract
{
    /// <summary>
    /// How long the daemon waits for the answer. The user reads a dialog before the editor answers,
    /// so the ordinary bridge timeout would cut them off.
    /// </summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(10);

    /// <summary>The parameters of the tool.</summary>
    public static class Request
    {
        /// <summary>The identifier of the package to install.</summary>
        public const string PackageId = "packageId";

        /// <summary>Optional version to install. Absent means the highest stable version.</summary>
        public const string Version = "version";
    }

    /// <summary>The properties of the object the tool answers with.</summary>
    public static class Result
    {
        /// <summary>What happened, one of the values in <see cref="Statuses"/>.</summary>
        public const string Status = "status";

        /// <summary>The identifier of the package, as the package source spells it when it was found.</summary>
        public const string PackageId = "packageId";

        /// <summary>The version that was chosen, absent when the package was not found.</summary>
        public const string Version = "version";

        /// <summary>The name of the package source the package comes from.</summary>
        public const string SourceName = "sourceName";

        /// <summary>The location of that package source.</summary>
        public const string Source = "source";

        /// <summary>The version already in the environment, present only when the package is installed.</summary>
        public const string InstalledVersion = "installedVersion";
    }

    /// <summary>The values of <see cref="Result.Status"/>.</summary>
    public static class Statuses
    {
        /// <summary>The user agreed, and the editor is closing to install the package and restart.</summary>
        public const string Restarting = "restarting";

        /// <summary>The user said no in the dialog, and nothing changed.</summary>
        public const string Declined = "declined";

        /// <summary>No package source of the editor has the package, or the requested version of it.</summary>
        public const string NotFound = "notFound";

        /// <summary>The environment already lists the package, so nothing was asked.</summary>
        public const string AlreadyInstalled = "alreadyInstalled";

        /// <summary>The package needs its licence accepted, which only the package manager asks for.</summary>
        public const string LicenseRequired = "licenseRequired";

        /// <summary>
        /// The editor is already asking the user about an install, or is about to close for one, so
        /// it did not ask about this package and nothing changed.
        /// </summary>
        public const string Busy = "busy";
    }
}
