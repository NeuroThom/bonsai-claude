using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Extracts the embedded terminal page and xterm.js assets to a local folder which
    /// WebView2 serves through a virtual host mapping.
    /// </summary>
    static class TerminalAssets
    {
        const string ResourcePrefix = "Assets/";
        const string EntryPage = "index.html";

        /// <summary>
        /// Returns the folder containing the extracted assets, extracting them first if needed.
        /// The folder name carries a hash of the asset contents, so a new build with changed
        /// assets never serves stale files and concurrent editor instances share one copy.
        /// </summary>
        public static string EnsureExtracted(string rootFolder)
        {
            var assembly = typeof(TerminalAssets).Assembly;
            var resourceNames = assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var contents = resourceNames.Select(name => ReadResource(assembly, name)).ToArray();

            string hash;
            using (var sha = SHA256.Create())
            {
                foreach (var content in contents)
                {
                    sha.TransformBlock(content, 0, content.Length, null, 0);
                }

                sha.TransformFinalBlock(new byte[0], 0, 0);
                hash = BitConverter.ToString(sha.Hash, 0, 8).Replace("-", string.Empty).ToLowerInvariant();
            }

            var folder = Path.Combine(rootFolder, "assets-" + hash);
            if (File.Exists(Path.Combine(folder, EntryPage)))
            {
                return folder;
            }

            Directory.CreateDirectory(rootFolder);
            var staging = Path.Combine(rootFolder, "staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            for (int i = 0; i < resourceNames.Length; i++)
            {
                var fileName = resourceNames[i].Substring(ResourcePrefix.Length);
                File.WriteAllBytes(Path.Combine(staging, fileName), contents[i]);
            }

            try
            {
                Directory.Move(staging, folder);
            }
            catch (IOException)
            {
                // Another instance extracted the same assets first.
                Directory.Delete(staging, true);
            }

            return folder;
        }

        static byte[] ReadResource(Assembly assembly, string name)
        {
            using (var stream = assembly.GetManifestResourceStream(name))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }
    }
}
