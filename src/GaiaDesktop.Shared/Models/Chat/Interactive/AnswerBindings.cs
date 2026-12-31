using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GaiaDesktop.Shared.Models.Chat.Interactive;

public sealed partial class AnswerBindings(AnswerDocument document, IReadOnlyDictionary<string, string> inputs)
{
    private readonly Dictionary<string, AnswerNode> nodes = document.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
    private readonly Dictionary<string, object> cache = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\{([A-Za-z][a-zA-Z0-9_]{0,39})\}")]
    internal static partial Regex Reference();

    [GeneratedRegex(@"\G(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)")]
    private static partial Regex Number();

    private object Read(string id)
    {
        if (!nodes.TryGetValue(id, out var node)) return "—";
        if (node.Input) return inputs.GetValueOrDefault(id, node.Initial);
        if (node.Kind != "metric") return "—";
        if (cache.TryGetValue(id, out var result)) return result;

        cache[id] = "—";
        return cache[id] = Evaluate(node.Value);
    }

    private static string Format(object value) => value is double d
        ? d.ToString("G12", CultureInfo.InvariantCulture) : (string)value;

    private object Evaluate(string source)
    {
        if (source.StartsWith('='))
        {
            try
            {
                return new Expression(source, Read).Calculate();
            }
            catch (FormatException)
            {
                return "—";
            }
        }

        var text = new StringBuilder();
        int index = 0;
        foreach (Match match in Reference().Matches(source))
        {
            var result = Read(match.Groups[1].Value);
            if (match.Length == source.Length) return result;
            text.Append(source, index, match.Index - index).Append(Format(result));
            if (text.Length >= 1200) return text.ToString(0, 1200);
            index = match.Index + match.Length;
        }

        text.Append(source.AsSpan(index));
        return text.ToString(0, Math.Min(1200, text.Length));
    }

    private string Resolve(string source, bool numeric = false) => Evaluate(source) switch
    {
        "true" when numeric => "1",
        "false" when numeric => "0",
        var result => Format(result)
    };

    public AnswerNode Resolve(AnswerNode node)
    {
        if (document.Version == 1)
            return node;

        return node with
        {
            Label = Resolve(node.Label),
            Value = node.Input || node.Kind == "metric" ? Format(Read(node.Id)) : Resolve(node.Value, node.Kind == "progress"),
            Items = [.. node.Items.Select(item => new AnswerItem(Resolve(item.Label),
                node.Kind is "options" or "select" ? item.Value : Resolve(item.Value, node.Kind is "line" or "bars" or "pie"),
                Resolve(item.Detail)))]
        };
    }

    // Two stacks keep deeply nested metric dependencies from multiplying parser recursion.
    // References resolve to numeric operands only. Input never becomes executable source.
    private sealed class Expression(string source, Func<string, object> read)
    {
        private readonly Stack<char> operations = new();
        private readonly Stack<double> values = new();

        private static double Scalar(object input)
        {
            if (input is double d) return d;
            var text = ((string)input).Trim();
            if (text == "true") return 1;
            if (text == "false") return 0;
            if (double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) && !text.Contains('\0')) return value;
            throw new FormatException();
        }

        private static int Priority(char op) => op switch
        {
            '~' or '#' => 3,
            '*' or '/' => 2,
            '+' or '-' => 1,
            _ => 0
        };

        private void Apply()
        {
            var op = operations.Pop();
            if (!values.TryPop(out var right)) throw new FormatException();
            if (op is '~' or '#')
            {
                values.Push(op == '~' ? -right : right);
                return;
            }

            if (!values.TryPop(out var left)) throw new FormatException();
            values.Push(op switch
            {
                '+' => left + right,
                '-' => left - right,
                '*' => left * right,
                '/' => left / right,
                _ => throw new FormatException()
            });
        }

        public double Calculate()
        {
            bool operand = true;
            int count = 0;
            for (int index = 1; index < source.Length; index++)
            {
                var c = source[index];
                if (char.IsWhiteSpace(c)) continue;
                if (operand)
                {
                    if (++count > 128) throw new FormatException();
                    operand = ReadOperand(c, ref index);
                }
                else if (c == ')')
                {
                    CloseParenthesis();
                }
                else
                {
                    PushOperator(c);
                    operand = true;
                }
            }

            if (operand) throw new FormatException();
            while (operations.Count > 0) Apply();
            return values.Count == 1 && double.IsFinite(values.Peek()) ? values.Pop() : throw new FormatException();
        }

        // Prefixes leave the expression waiting for an operand.
        private bool ReadOperand(char c, ref int index)
        {
            if (c is '(' or '+' or '-')
            {
                operations.Push(c switch { '(' => '(', '-' => '~', _ => '#' });
                return true;
            }

            var match = (c == '{' ? Reference() : Number()).Match(source, index);
            if (!match.Success || match.Index != index) throw new FormatException();
            values.Push(Scalar(c == '{' ? read(match.Groups[1].Value) : match.Value));
            index += match.Length - 1;
            return false;
        }

        private void CloseParenthesis()
        {
            while (operations.TryPeek(out char op) && op != '(') Apply();
            if (!operations.TryPop(out _)) throw new FormatException();
        }

        private void PushOperator(char c)
        {
            if (c is not ('+' or '-' or '*' or '/')) throw new FormatException();
            while (operations.TryPeek(out char prev) && Priority(prev) >= Priority(c)) Apply();
            operations.Push(c);
        }
    }
}
