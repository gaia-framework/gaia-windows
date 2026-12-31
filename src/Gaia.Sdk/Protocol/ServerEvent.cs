using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Gaia.Sdk.Protocol;

internal sealed record ServerEvent(string? Name, long? Sequence, string Data)
{
    internal static ServerEvent Parse(string block)
    {
        string? name = null;
        long? sequence = null;
        var data = new List<string>();
        using var lines = new StringReader(block);
        while (lines.ReadLine() is { } line)
        {
            int split = line.IndexOf(':');
            var field = split < 0 ? line : line[..split];
            var value = split < 0 ? "" : line[(split + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            switch (field)
            {
                case "event": name = value; break;
                case "data": data.Add(value); break;
                case "id" when long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id):
                    sequence = id;
                    break;
            }
        }
        return new(name, sequence, string.Join('\n', data));
    }

    internal static async IAsyncEnumerable<ServerEvent> ReadAsync(HttpContent content, [EnumeratorCancellation] CancellationToken token)
    {
        using var reader = new StreamReader(await content.ReadAsStreamAsync(token), Encoding.UTF8);
        var block = new EventBlock();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                if (block.Append(buffer[i]) is { Data.Length: > 0 } item)
                {
                    // A single read can contain several events. The consumer can cancel between them.
                    token.ThrowIfCancellationRequested();
                    yield return item;
                }
            }
        }
    }

    private sealed class EventBlock
    {
        private readonly StringBuilder block = new();
        private int lineStart;
        private bool previousWasCr;

        public ServerEvent? Append(char ch)
        {
            if (ch == '\n' && previousWasCr)
            {
                previousWasCr = false;
                return null;
            }

            previousWasCr = ch == '\r';
            bool newline = ch is '\r' or '\n';
            if (newline && block.Length == lineStart)
            {
                var item = Parse(block.ToString());
                block.Clear();
                lineStart = 0;
                return item;
            }

            // Bound the entire block, including an unfinished line and non-data fields.
            if (block.Length >= 1_048_576) throw new InvalidDataException("Stream exceeded the event limit.");
            block.Append(newline ? '\n' : ch);
            if (newline) lineStart = block.Length;
            return null;
        }
    }
}
