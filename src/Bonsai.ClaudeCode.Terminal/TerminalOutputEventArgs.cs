using System;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Provides data for the <see cref="ConPtySession.OutputReceived"/> event.
    /// </summary>
    public class TerminalOutputEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TerminalOutputEventArgs"/> class
        /// with the specified chunk of pseudoconsole output.
        /// </summary>
        /// <param name="data">The raw UTF-8 bytes written by the pseudoconsole.</param>
        public TerminalOutputEventArgs(byte[] data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// Gets the raw UTF-8 bytes written by the pseudoconsole, including VT escape sequences.
        /// A multibyte character may be split across two consecutive chunks.
        /// </summary>
        public byte[] Data { get; }
    }
}
