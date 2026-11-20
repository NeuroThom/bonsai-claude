using System;
using System.Collections.Generic;
using System.Text;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Specifies the control a terminal toolbar item is rendered as.
    /// </summary>
    public enum TerminalToolbarItemKind
    {
        /// <summary>
        /// A read only piece of text, which raises no activation.
        /// </summary>
        Label,

        /// <summary>
        /// A push button, which raises an activation when it is pressed.
        /// </summary>
        Button,

        /// <summary>
        /// A two state button, which carries a checked state and raises an activation
        /// carrying the new state when it is pressed.
        /// </summary>
        Toggle
    }

    /// <summary>
    /// Represents one item of the toolbar rendered above the terminal.
    /// </summary>
    /// <remarks>
    /// The control knows nothing about what an item means. The host supplies the items, names
    /// each of them with an identifier of its own choosing, and is told that identifier when the
    /// user activates the item.
    /// </remarks>
    public class TerminalToolbarItem
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TerminalToolbarItem"/> class.
        /// </summary>
        /// <param name="id">The identifier the host knows this item by.</param>
        /// <param name="kind">The control the item is rendered as.</param>
        /// <param name="text">The text shown on the item.</param>
        public TerminalToolbarItem(string id, TerminalToolbarItemKind kind, string text)
        {
            if (string.IsNullOrEmpty(id))
            {
                throw new ArgumentException("An item identifier must be specified.", nameof(id));
            }

            Id = id;
            Kind = kind;
            Text = text;
            Enabled = true;
        }

        /// <summary>
        /// Gets the identifier the host knows this item by.
        /// </summary>
        public string Id { get; private set; }

        /// <summary>
        /// Gets the control the item is rendered as.
        /// </summary>
        public TerminalToolbarItemKind Kind { get; private set; }

        /// <summary>
        /// Gets or sets the text shown on the item.
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the item can be activated. A disabled item is
        /// shown dimmed and is skipped by the keyboard.
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether a <see cref="TerminalToolbarItemKind.Toggle"/>
        /// is checked. The value is ignored for the other kinds.
        /// </summary>
        public bool Checked { get; set; }

        /// <summary>
        /// Creates a copy of this item.
        /// </summary>
        /// <returns>A new <see cref="TerminalToolbarItem"/> with the same values.</returns>
        public TerminalToolbarItem Clone()
        {
            return (TerminalToolbarItem)MemberwiseClone();
        }

        internal string ToJson()
        {
            var json = new StringBuilder();
            AppendJson(json);
            return json.ToString();
        }

        internal static string ToJson(IEnumerable<TerminalToolbarItem> items)
        {
            var json = new StringBuilder();
            json.Append('[');
            var first = true;
            foreach (var item in items)
            {
                if (!first)
                {
                    json.Append(',');
                }

                first = false;
                item.AppendJson(json);
            }

            json.Append(']');
            return json.ToString();
        }

        void AppendJson(StringBuilder json)
        {
            json.Append("{\"id\":").Append(JavaScriptString.Quote(Id));
            json.Append(",\"kind\":").Append(JavaScriptString.Quote(KindName(Kind)));
            json.Append(",\"text\":").Append(JavaScriptString.Quote(Text ?? string.Empty));
            json.Append(",\"enabled\":").Append(Enabled ? "true" : "false");
            json.Append(",\"checked\":").Append(Checked ? "true" : "false");
            json.Append('}');
        }

        static string KindName(TerminalToolbarItemKind kind)
        {
            switch (kind)
            {
                case TerminalToolbarItemKind.Button: return "button";
                case TerminalToolbarItemKind.Toggle: return "toggle";
                default: return "label";
            }
        }
    }
}
