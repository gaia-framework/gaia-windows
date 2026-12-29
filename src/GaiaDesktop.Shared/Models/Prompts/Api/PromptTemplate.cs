using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Gaia.Sdk.Contracts.Models.Prompts.Api;

namespace GaiaDesktop.Shared.Models.Prompts.Api
{
    public static class PromptTemplate
    {
        private const string InputVariableType = "input_variable";

        private static readonly Regex VariableRegex =
            new(@"{{([^{}]+)}}", RegexOptions.NonBacktracking);

        private static readonly Regex EmptyVariableRegex =
            new(@"{{\s*}}", RegexOptions.NonBacktracking);

        private static readonly Regex ValidNameRegex =
            new(@"^[a-z0-9_]+$", RegexOptions.NonBacktracking);

        public static bool HasEmptyVariables(string template) =>
            !string.IsNullOrEmpty(template) && EmptyVariableRegex.IsMatch(template);

        public static bool IsValidVariableName(string name) =>
            !string.IsNullOrWhiteSpace(name) && ValidNameRegex.IsMatch(name.Trim());

        public static IReadOnlyList<string> ExtractVariables(string template)
        {
            template ??= string.Empty;

            var set = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>();
            foreach (Match match in VariableRegex.Matches(template))
            {
                var name = match.Groups[1].Value.Trim();
                if (IsValidVariableName(name) && set.Add(name))
                    result.Add(name);
            }

            return result;
        }

        public static IReadOnlyList<string> ExtractVariables(IEnumerable<PromptContentPiece> content)
        {
            if (content == null) return Array.Empty<string>();

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>();

            foreach (var piece in content)
            {
                if (piece == null)
                    continue;

                if (string.Equals(piece.Type, InputVariableType, StringComparison.OrdinalIgnoreCase))
                {
                    AddVariable((piece.Name ?? string.Empty).Trim(), seen, result);
                    continue;
                }

                foreach (var variable in ExtractVariables(piece.Text ?? string.Empty))
                    AddVariable(variable, seen, result);
            }

            return result;
        }

        public static IReadOnlyList<PromptContentPiece> Parse(string template)
        {
            template ??= string.Empty;

            var result = new List<PromptContentPiece>();
            var lastIndex = 0;

            foreach (Match match in VariableRegex.Matches(template))
            {
                var name = match.Groups[1].Value.Trim();
                if (!IsValidVariableName(name))
                    continue;

                if (match.Index > lastIndex)
                {
                    var text = template.Substring(lastIndex, match.Index - lastIndex);
                    if (text.Length > 0)
                        result.Add(PromptContentPiece.TextPiece(text));
                }

                result.Add(PromptContentPiece.VariablePiece(name));
                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < template.Length)
            {
                var tail = template.Substring(lastIndex);
                // Keep at least one text piece, even if empty, so editor can roundtrip.
                result.Add(PromptContentPiece.TextPiece(tail));
            }
            else if (result.Count == 0)
            {
                result.Add(PromptContentPiece.TextPiece(string.Empty));
            }

            return result;
        }

        public static bool IsEmptyContent(IReadOnlyList<PromptContentPiece> content)
        {
            if (content == null || content.Count == 0)
                return true;

            if (content.Count == 1 &&
                string.Equals(content[0].Type, "text", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(content[0].Text))
                return true;

            // Otherwise: any variable or any non-whitespace text => not empty
            return !content.Any(p =>
                (string.Equals(p.Type, InputVariableType, StringComparison.OrdinalIgnoreCase) &&
                 IsValidVariableName(p.Name ?? string.Empty))
                ||
                (string.Equals(p.Type, "text", StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(p.Text)));
        }

        public static string Reconstruct(IEnumerable<PromptContentPiece> content)
        {
            if (content == null) return string.Empty;

            var sb = new StringBuilder();
            foreach (var piece in content)
            {
                if (piece == null) continue;

                if (string.Equals(piece.Type, InputVariableType, StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("{{").Append(piece.Name).Append("}}");
                }
                else
                {
                    sb.Append(piece.Text);
                }
            }
            return sb.ToString();
        }

        public static PromptRenderResult Render(
            IEnumerable<PromptContentPiece> content,
            IReadOnlyDictionary<string, string>? values)
        {
            values ??= new Dictionary<string, string>(StringComparer.Ordinal);

            var pieces = (content ?? Array.Empty<PromptContentPiece>()).Where(piece => piece != null).ToList();
            var requiredVariables = ExtractVariables(pieces);
            var missingVariables = requiredVariables
                .Where(name => !values.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
                .ToList();

            var sb = new StringBuilder();
            foreach (var piece in pieces)
            {
                if (string.Equals(piece.Type, InputVariableType, StringComparison.OrdinalIgnoreCase))
                {
                    var key = (piece.Name ?? string.Empty).Trim();
                    if (values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v))
                        sb.Append(v);
                    else
                        sb.Append("{{").Append(piece.Name).Append("}}");
                }
                else
                {
                    sb.Append(ReplaceTextVariables(piece.Text ?? string.Empty, values));
                }
            }

            return new PromptRenderResult(sb.ToString(), missingVariables);
        }

        private static string ReplaceTextVariables(string text, IReadOnlyDictionary<string, string> values) =>
            VariableRegex.Replace(text, match =>
            {
                var name = match.Groups[1].Value.Trim();
                return IsValidVariableName(name)
                    && values.TryGetValue(name, out var value)
                    && !string.IsNullOrWhiteSpace(value)
                        ? value
                        : match.Value;
            });

        private static void AddVariable(string name, HashSet<string> seen, List<string> result)
        {
            if (IsValidVariableName(name) && seen.Add(name))
                result.Add(name);
        }

        public static string RenameVariableInTemplate(string template, string oldName, string newName)
        {
            template ??= string.Empty;
            oldName = (oldName ?? string.Empty).Trim();
            newName = (newName ?? string.Empty).Trim();

            if (!IsValidVariableName(oldName) || !IsValidVariableName(newName))
                return template;

            var replacement = "{{" + newName + "}}";
            return VariableRegex.Replace(template, match =>
                string.Equals(match.Groups[1].Value.Trim(), oldName, StringComparison.Ordinal)
                    ? replacement
                    : match.Value);
        }
    }

    public sealed record PromptRenderResult(string Text, IReadOnlyList<string> MissingVariables)
    {
        public bool IsComplete => MissingVariables.Count == 0;
    }
}
