using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Carries the Claude Code conversation of the panel across an editor restart, such as the
    /// one the editor makes after installing a package or reloading its extensions.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every conversation the panel starts is given its own id with <c>--session-id</c>. When the
    /// editor closes in order to restart, the plugin writes a record holding that id, the folder
    /// the session ran in, the time and whether the panel was showing. When the next editor starts
    /// in the same folder within <see cref="MaxAge"/>, its first session resumes the conversation
    /// with <c>--resume</c> instead of starting a new one, and the panel is shown again if it was
    /// showing. Any other start, and the New session button, begins a fresh conversation.
    /// </para>
    /// <para>
    /// A record is one small text file under
    /// <c>%LOCALAPPDATA%\Bonsai.ClaudeCode\Restart</c>, named after the folder, so editors in
    /// different folders never share one. A record is deleted when it is used, when it is found
    /// to be too old, and when any record is written while it is too old, so the folder never
    /// holds more than the editors restarting at that moment.
    /// </para>
    /// </remarks>
    static class SessionRestart
    {
        /// <summary>How long a record waits for the editor to come back.</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

        const string RestartFolderName = "Restart";
        const string RecordExtension = ".txt";
        const string SessionIdKey = "sessionId";
        const string FolderKey = "folder";
        const string SavedKey = "savedUtc";
        const string PanelKey = "panelShowing";
        const string ConfigDirectoryVariable = "CLAUDE_CONFIG_DIR";
        const string TranscriptExtension = ".jsonl";

        /// <summary>The folder the records are kept in.</summary>
        public static string RecordFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Bonsai.ClaudeCode",
                    RestartFolderName);
            }
        }

        /// <summary>Creates the id of a new conversation, in the form <c>--session-id</c> accepts.</summary>
        public static string NewSessionId()
        {
            return Guid.NewGuid().ToString("D");
        }

        /// <summary>
        /// Returns whether a closing editor is about to restart rather than exit. The editor says
        /// so in the name of its result, which is <c>Exit</c> only when the user really leaves.
        /// </summary>
        /// <param name="editorResult">The name of the editor result, or null when it is unknown.</param>
        public static bool IsRestart(string editorResult)
        {
            return !string.IsNullOrEmpty(editorResult)
                && !string.Equals(editorResult, "Exit", StringComparison.Ordinal);
        }

        /// <summary>
        /// Decides whether a session starting now in <paramref name="folder"/> resumes the
        /// conversation in <paramref name="record"/>.
        /// </summary>
        /// <param name="record">The record left by the editor which restarted, or null.</param>
        /// <param name="folder">The folder the new session starts in.</param>
        /// <param name="nowUtc">The current time.</param>
        /// <param name="transcriptExists">
        /// Reads whether Claude Code kept a transcript for a session id. A conversation in which
        /// nothing was said has none, and resuming it would fail.
        /// </param>
        /// <returns>The id of the conversation to resume, or null to start a fresh one.</returns>
        public static string Decide(
            RestartRecord record,
            string folder,
            DateTime nowUtc,
            Func<string, bool> transcriptExists)
        {
            if (!IsFresh(record, folder, nowUtc))
            {
                return null;
            }

            return transcriptExists == null || transcriptExists(record.SessionId) ? record.SessionId : null;
        }

        /// <summary>
        /// Returns whether a record was left for <paramref name="folder"/> recently enough to be
        /// used, and names a well formed session id.
        /// </summary>
        public static bool IsFresh(RestartRecord record, string folder, DateTime nowUtc)
        {
            if (record == null || string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(record.Folder))
            {
                return false;
            }

            Guid id;
            if (!Guid.TryParse(record.SessionId, out id))
            {
                return false;
            }

            var age = nowUtc - record.SavedUtc;
            return age >= TimeSpan.Zero
                && age <= MaxAge
                && SessionDirectory.SamePath(SessionDirectory.Normalize(record.Folder), SessionDirectory.Normalize(folder));
        }

        /// <summary>
        /// Writes the record of a restarting editor, replacing any record for the same folder and
        /// deleting records which are too old to be used.
        /// </summary>
        /// <param name="recordFolder">The folder the records are kept in.</param>
        /// <param name="record">The record to write.</param>
        public static void Save(string recordFolder, RestartRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            Directory.CreateDirectory(recordFolder);
            DeleteExpired(recordFolder, record.SavedUtc);
            var text = new StringBuilder();
            text.Append(SessionIdKey).Append('=').AppendLine(record.SessionId);
            text.Append(FolderKey).Append('=').AppendLine(record.Folder);
            text.Append(SavedKey).Append('=').AppendLine(record.SavedUtc.ToString("o", CultureInfo.InvariantCulture));
            text.Append(PanelKey).Append('=').AppendLine(record.PanelShowing ? "true" : "false");
            File.WriteAllText(RecordPath(recordFolder, record.Folder), text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// Reads the record left for <paramref name="folder"/> without using it up, or returns
        /// null when there is none that is fresh. A record which is too old is deleted.
        /// </summary>
        public static RestartRecord Find(string recordFolder, string folder, DateTime nowUtc)
        {
            var path = RecordPath(recordFolder, folder);
            var record = Read(path);
            if (record != null && !IsFresh(record, folder, nowUtc))
            {
                Delete(path);
                return null;
            }

            return record;
        }

        /// <summary>
        /// Reads and deletes the record left for <paramref name="folder"/>, so that it is used by
        /// one session at most. Returns null when there is none that is fresh.
        /// </summary>
        public static RestartRecord Take(string recordFolder, string folder, DateTime nowUtc)
        {
            var path = RecordPath(recordFolder, folder);
            var record = Read(path);
            Delete(path);
            return record != null && IsFresh(record, folder, nowUtc) ? record : null;
        }

        /// <summary>
        /// Returns whether Claude Code holds a transcript for the specified session, in any of its
        /// project folders. Claude Code writes the transcript only once something has been said.
        /// </summary>
        public static bool TranscriptExists(string sessionId)
        {
            var configDirectory = Environment.GetEnvironmentVariable(ConfigDirectoryVariable);
            if (string.IsNullOrEmpty(configDirectory))
            {
                configDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".claude");
            }

            return TranscriptExists(Path.Combine(configDirectory, "projects"), sessionId);
        }

        /// <summary>The same as <see cref="TranscriptExists(string)"/>, below a given projects folder.</summary>
        internal static bool TranscriptExists(string projectsFolder, string sessionId)
        {
            try
            {
                if (!Directory.Exists(projectsFolder))
                {
                    return false;
                }

                foreach (var project in Directory.EnumerateDirectories(projectsFolder))
                {
                    if (File.Exists(Path.Combine(project, sessionId + TranscriptExtension)))
                    {
                        return true;
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (ArgumentException)
            {
            }

            return false;
        }

        /// <summary>
        /// The file holding the record of a folder. The name is a hash of the folder, because a
        /// path cannot be a file name, and the case of the path does not change the name.
        /// </summary>
        internal static string RecordPath(string recordFolder, string folder)
        {
            var key = SessionDirectory.Normalize(folder ?? string.Empty).ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var name = new StringBuilder();
                for (int i = 0; i < 8; i++)
                {
                    name.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return Path.Combine(recordFolder, name.ToString() + RecordExtension);
            }
        }

        static RestartRecord Read(string path)
        {
            string[] lines;
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                lines = File.ReadAllLines(path);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var separator = line.IndexOf('=');
                if (separator > 0)
                {
                    values[line.Substring(0, separator)] = line.Substring(separator + 1);
                }
            }

            string sessionId, folder, saved, panel;
            DateTime savedUtc;
            if (!values.TryGetValue(SessionIdKey, out sessionId) ||
                !values.TryGetValue(FolderKey, out folder) ||
                !values.TryGetValue(SavedKey, out saved) ||
                !DateTime.TryParse(saved, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out savedUtc))
            {
                return null;
            }

            values.TryGetValue(PanelKey, out panel);
            return new RestartRecord(
                sessionId,
                folder,
                savedUtc.ToUniversalTime(),
                string.Equals(panel, "true", StringComparison.OrdinalIgnoreCase));
        }

        static void DeleteExpired(string recordFolder, DateTime nowUtc)
        {
            try
            {
                foreach (var path in Directory.GetFiles(recordFolder, "*" + RecordExtension))
                {
                    var record = Read(path);
                    if (record == null || nowUtc - record.SavedUtc > MaxAge)
                    {
                        Delete(path);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        static void Delete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Holds the conversation of the panel as it was when the editor began to close. The record is
    /// written later, when the plugin is disposed, and by then the terminal may already have
    /// reported that the session ended, so nothing is read from the panel at that point.
    /// </summary>
    sealed class RestartCapture
    {
        string sessionId;
        string folder;
        bool panelShowing;

        /// <summary>Gets a value indicating whether a conversation was captured.</summary>
        public bool HasConversation
        {
            get { return sessionId != null; }
        }

        /// <summary>
        /// Captures the conversation while the editor is closing. A close which was cancelled, for
        /// example by answering Cancel when the editor asks about unsaved changes, forgets anything
        /// captured before, so a later close starts from nothing.
        /// </summary>
        /// <param name="cancelled">Whether the close has been cancelled.</param>
        /// <param name="sessionActive">Whether the panel is running a session.</param>
        /// <param name="sessionId">The id of the conversation of that session.</param>
        /// <param name="sessionFolder">The folder the session runs in.</param>
        /// <param name="showing">Whether the panel is on screen.</param>
        public void OnClosing(bool cancelled, bool sessionActive, string sessionId, string sessionFolder, bool showing)
        {
            if (cancelled || !sessionActive || string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(sessionFolder))
            {
                Clear();
                return;
            }

            this.sessionId = sessionId;
            folder = sessionFolder;
            panelShowing = showing;
        }

        /// <summary>Forgets the captured conversation.</summary>
        public void Clear()
        {
            sessionId = null;
            folder = null;
            panelShowing = false;
        }

        /// <summary>
        /// Returns the record to leave for the next editor, or null when no conversation was captured
        /// or the editor is leaving for good rather than restarting.
        /// </summary>
        /// <param name="editorResult">The name of the editor result, or null when it is unknown.</param>
        /// <param name="nowUtc">The current time.</param>
        public RestartRecord CreateRecord(string editorResult, DateTime nowUtc)
        {
            if (!HasConversation || !SessionRestart.IsRestart(editorResult))
            {
                return null;
            }

            return new RestartRecord(sessionId, folder, nowUtc, panelShowing);
        }
    }

    /// <summary>
    /// What a restarting editor leaves for the editor which replaces it.
    /// </summary>
    sealed class RestartRecord
    {
        public RestartRecord(string sessionId, string folder, DateTime savedUtc, bool panelShowing)
        {
            SessionId = sessionId;
            Folder = folder;
            SavedUtc = savedUtc;
            PanelShowing = panelShowing;
        }

        /// <summary>Gets the id of the conversation to resume.</summary>
        public string SessionId { get; private set; }

        /// <summary>Gets the folder the conversation ran in.</summary>
        public string Folder { get; private set; }

        /// <summary>Gets the time the editor closed.</summary>
        public DateTime SavedUtc { get; private set; }

        /// <summary>Gets a value indicating whether the panel was showing when the editor closed.</summary>
        public bool PanelShowing { get; private set; }
    }
}
