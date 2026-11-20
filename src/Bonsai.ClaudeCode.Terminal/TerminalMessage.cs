using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Represents a message posted by the terminal page to the host.
    /// </summary>
    [DataContract]
    class TerminalMessage
    {
        static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(TerminalMessage));

        [DataMember(Name = "type")]
        public string Type { get; set; }

        [DataMember(Name = "data")]
        public string Data { get; set; }

        [DataMember(Name = "cols")]
        public int Columns { get; set; }

        [DataMember(Name = "rows")]
        public int Rows { get; set; }

        [DataMember(Name = "uri")]
        public string Uri { get; set; }

        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "checked")]
        public bool Checked { get; set; }

        public static TerminalMessage Parse(string json)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (TerminalMessage)Serializer.ReadObject(stream);
            }
        }
    }
}
