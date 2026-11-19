using System.Globalization;
using System.Text;

namespace Bonsai.ClaudeCode.Terminal
{
    static class JavaScriptString
    {
        /// <summary>
        /// Encodes a string as a double quoted JSON string literal, which is also a valid
        /// JavaScript expression.
        /// </summary>
        public static string Quote(string value)
        {
            var result = new StringBuilder(value.Length + 2);
            result.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': result.Append("\\\""); break;
                    case '\\': result.Append("\\\\"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default:
                        // Control characters and the JavaScript line terminators U+2028 and
                        // U+2029 are escaped so the literal is safe inside a script.
                        if (c < ' ' || c == (char)0x2028 || c == (char)0x2029)
                        {
                            result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else result.Append(c);
                        break;
                }
            }

            result.Append('"');
            return result.ToString();
        }
    }
}
