using System;
using System.Drawing;
using System.Globalization;
using System.Text;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Represents the colors and font of a terminal, in the shape of an xterm.js theme.
    /// </summary>
    public class TerminalTheme
    {
        /// <summary>
        /// The default CSS font family list: Cascadia Mono, falling back to Consolas.
        /// </summary>
        public const string DefaultFontFamily = "'Cascadia Mono', Consolas, 'Courier New', monospace";

        /// <summary>
        /// The default font size, in CSS pixels, matching the VS Code integrated terminal.
        /// </summary>
        public const float DefaultFontSize = 14;

        /// <summary>
        /// Initializes a new instance of the <see cref="TerminalTheme"/> class with the
        /// default dark palette.
        /// </summary>
        public TerminalTheme()
        {
            FontFamily = DefaultFontFamily;
            FontSize = DefaultFontSize;
            SetDarkColors(this);
        }

        /// <summary>
        /// Gets a new theme matching the VS Code default dark terminal palette (Dark Modern).
        /// </summary>
        public static TerminalTheme Dark
        {
            get { return new TerminalTheme(); }
        }

        /// <summary>
        /// Gets a new theme matching the VS Code default light terminal palette (Light Modern).
        /// </summary>
        public static TerminalTheme Light
        {
            get
            {
                var theme = new TerminalTheme();
                SetLightColors(theme);
                return theme;
            }
        }

        /// <summary>
        /// Gets or sets the CSS font family list used to render the terminal.
        /// </summary>
        public string FontFamily { get; set; }

        /// <summary>
        /// Gets or sets the font size, in CSS pixels.
        /// </summary>
        public float FontSize { get; set; }

        /// <summary>
        /// Gets or sets the background color of the terminal and the hosting page.
        /// </summary>
        public Color Background { get; set; }

        /// <summary>
        /// Gets or sets the default foreground color.
        /// </summary>
        public Color Foreground { get; set; }

        /// <summary>
        /// Gets or sets the cursor color.
        /// </summary>
        public Color Cursor { get; set; }

        /// <summary>
        /// Gets or sets the color drawn behind the cursor block, used for the character under the cursor.
        /// </summary>
        public Color CursorAccent { get; set; }

        /// <summary>
        /// Gets or sets the selection background color. Partial transparency is supported.
        /// </summary>
        public Color Selection { get; set; }

        /// <summary>
        /// Gets or sets the ANSI black color.
        /// </summary>
        public Color Black { get; set; }

        /// <summary>
        /// Gets or sets the ANSI red color.
        /// </summary>
        public Color Red { get; set; }

        /// <summary>
        /// Gets or sets the ANSI green color.
        /// </summary>
        public Color Green { get; set; }

        /// <summary>
        /// Gets or sets the ANSI yellow color.
        /// </summary>
        public Color Yellow { get; set; }

        /// <summary>
        /// Gets or sets the ANSI blue color.
        /// </summary>
        public Color Blue { get; set; }

        /// <summary>
        /// Gets or sets the ANSI magenta color.
        /// </summary>
        public Color Magenta { get; set; }

        /// <summary>
        /// Gets or sets the ANSI cyan color.
        /// </summary>
        public Color Cyan { get; set; }

        /// <summary>
        /// Gets or sets the ANSI white color.
        /// </summary>
        public Color White { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright black color.
        /// </summary>
        public Color BrightBlack { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright red color.
        /// </summary>
        public Color BrightRed { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright green color.
        /// </summary>
        public Color BrightGreen { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright yellow color.
        /// </summary>
        public Color BrightYellow { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright blue color.
        /// </summary>
        public Color BrightBlue { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright magenta color.
        /// </summary>
        public Color BrightMagenta { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright cyan color.
        /// </summary>
        public Color BrightCyan { get; set; }

        /// <summary>
        /// Gets or sets the ANSI bright white color.
        /// </summary>
        public Color BrightWhite { get; set; }

        /// <summary>
        /// Creates a copy of this theme.
        /// </summary>
        /// <returns>A new <see cref="TerminalTheme"/> with the same values.</returns>
        public TerminalTheme Clone()
        {
            return (TerminalTheme)MemberwiseClone();
        }

        // Palettes from the VS Code terminal color registry and the Dark Modern and
        // Light Modern themes, which set the terminal background and foreground.
        static void SetDarkColors(TerminalTheme theme)
        {
            theme.Background = ColorTranslator.FromHtml("#181818");
            theme.Foreground = ColorTranslator.FromHtml("#CCCCCC");
            theme.Cursor = ColorTranslator.FromHtml("#AEAFAD");
            theme.CursorAccent = ColorTranslator.FromHtml("#181818");
            theme.Selection = ColorTranslator.FromHtml("#264F78");
            theme.Black = ColorTranslator.FromHtml("#000000");
            theme.Red = ColorTranslator.FromHtml("#CD3131");
            theme.Green = ColorTranslator.FromHtml("#0DBC79");
            theme.Yellow = ColorTranslator.FromHtml("#E5E510");
            theme.Blue = ColorTranslator.FromHtml("#2472C8");
            theme.Magenta = ColorTranslator.FromHtml("#BC3FBC");
            theme.Cyan = ColorTranslator.FromHtml("#11A8CD");
            theme.White = ColorTranslator.FromHtml("#E5E5E5");
            theme.BrightBlack = ColorTranslator.FromHtml("#666666");
            theme.BrightRed = ColorTranslator.FromHtml("#F14C4C");
            theme.BrightGreen = ColorTranslator.FromHtml("#23D18B");
            theme.BrightYellow = ColorTranslator.FromHtml("#F5F543");
            theme.BrightBlue = ColorTranslator.FromHtml("#3B8EEA");
            theme.BrightMagenta = ColorTranslator.FromHtml("#D670D6");
            theme.BrightCyan = ColorTranslator.FromHtml("#29B8DB");
            theme.BrightWhite = ColorTranslator.FromHtml("#E5E5E5");
        }

        static void SetLightColors(TerminalTheme theme)
        {
            theme.Background = ColorTranslator.FromHtml("#F8F8F8");
            theme.Foreground = ColorTranslator.FromHtml("#3B3B3B");
            theme.Cursor = ColorTranslator.FromHtml("#000000");
            theme.CursorAccent = ColorTranslator.FromHtml("#F8F8F8");
            theme.Selection = ColorTranslator.FromHtml("#ADD6FF");
            theme.Black = ColorTranslator.FromHtml("#000000");
            theme.Red = ColorTranslator.FromHtml("#CD3131");
            theme.Green = ColorTranslator.FromHtml("#00BC00");
            theme.Yellow = ColorTranslator.FromHtml("#949800");
            theme.Blue = ColorTranslator.FromHtml("#0451A5");
            theme.Magenta = ColorTranslator.FromHtml("#BC05BC");
            theme.Cyan = ColorTranslator.FromHtml("#0598BC");
            theme.White = ColorTranslator.FromHtml("#555555");
            theme.BrightBlack = ColorTranslator.FromHtml("#666666");
            theme.BrightRed = ColorTranslator.FromHtml("#CD3131");
            theme.BrightGreen = ColorTranslator.FromHtml("#14CE14");
            theme.BrightYellow = ColorTranslator.FromHtml("#B5BA00");
            theme.BrightBlue = ColorTranslator.FromHtml("#0451A5");
            theme.BrightMagenta = ColorTranslator.FromHtml("#BC05BC");
            theme.BrightCyan = ColorTranslator.FromHtml("#0598BC");
            theme.BrightWhite = ColorTranslator.FromHtml("#A5A5A5");
        }

        internal string ToJson()
        {
            var json = new StringBuilder();
            json.Append('{');
            AppendProperty(json, "fontFamily", JavaScriptString.Quote(FontFamily ?? DefaultFontFamily));
            AppendProperty(json, "fontSize", (FontSize > 0 ? FontSize : DefaultFontSize).ToString(CultureInfo.InvariantCulture));
            json.Append("\"theme\":{");
            AppendColor(json, "background", Background);
            AppendColor(json, "foreground", Foreground);
            AppendColor(json, "cursor", Cursor);
            AppendColor(json, "cursorAccent", CursorAccent);
            AppendColor(json, "selectionBackground", Selection);
            AppendColor(json, "selectionInactiveBackground", Selection);
            AppendColor(json, "black", Black);
            AppendColor(json, "red", Red);
            AppendColor(json, "green", Green);
            AppendColor(json, "yellow", Yellow);
            AppendColor(json, "blue", Blue);
            AppendColor(json, "magenta", Magenta);
            AppendColor(json, "cyan", Cyan);
            AppendColor(json, "white", White);
            AppendColor(json, "brightBlack", BrightBlack);
            AppendColor(json, "brightRed", BrightRed);
            AppendColor(json, "brightGreen", BrightGreen);
            AppendColor(json, "brightYellow", BrightYellow);
            AppendColor(json, "brightBlue", BrightBlue);
            AppendColor(json, "brightMagenta", BrightMagenta);
            AppendColor(json, "brightCyan", BrightCyan);
            AppendColor(json, "brightWhite", BrightWhite);
            json.Length--;
            json.Append("}}");
            return json.ToString();
        }

        static void AppendProperty(StringBuilder json, string name, string value)
        {
            json.Append('"').Append(name).Append("\":").Append(value).Append(',');
        }

        static void AppendColor(StringBuilder json, string name, Color color)
        {
            AppendProperty(json, name, "\"" + ToCssColor(color) + "\"");
        }

        internal static string ToCssColor(Color color)
        {
            var css = "#" + color.R.ToString("x2") + color.G.ToString("x2") + color.B.ToString("x2");
            return color.A == byte.MaxValue ? css : css + color.A.ToString("x2");
        }
    }
}
