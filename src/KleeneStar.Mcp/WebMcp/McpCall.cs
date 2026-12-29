using KleeneStar.Core.WebContent;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using WebExpress.WebCore.WebMessage;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// The refusal of a call, in words the model can act on.
    /// </summary>
    /// <param name="message">What is wrong.</param>
    public sealed class McpToolException(string message) : Exception(message)
    {
    }

    /// <summary>
    /// One call of a tool: who calls and with which arguments.
    /// </summary>
    public sealed class McpCall : IObjectArguments
    {
        /// <summary>
        /// The argument a critical call is confirmed by.
        /// </summary>
        public const string ConfirmationName = "confirmation";

        private readonly Dictionary<string, JsonElement> _arguments;

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="request">The request, or <see langword="null"/> to act as the ambient identity.</param>
        /// <param name="identityId">The owner of the token.</param>
        /// <param name="token">The token.</param>
        /// <param name="arguments">The arguments.</param>
        public McpCall(IRequest request, Guid identityId, AccessToken token, JsonElement? arguments)
        {
            Request = request;
            IdentityId = identityId;
            Token = token;
            _arguments = arguments is { ValueKind: JsonValueKind.Object } given
                ? given.EnumerateObject().GroupBy(x => x.Name).ToDictionary(x => x.Key, x => x.Last().Value)
                : [];
        }

        /// <summary>
        /// Gets the request.
        /// </summary>
        public IRequest Request { get; }

        /// <summary>
        /// Gets the owner of the token.
        /// </summary>
        public Guid IdentityId { get; }

        /// <summary>
        /// Gets the token.
        /// </summary>
        public AccessToken Token { get; }

        /// <summary>
        /// Gets the confirmation the call carries, or <see langword="null"/>.
        /// </summary>
        public string Confirmation => Text(ConfirmationName);

        /// <summary>
        /// Gets the preview the redeemed confirmation was checked against, or
        /// <see langword="null"/> while nothing is confirmed.
        /// </summary>
        public McpPreview Confirmed { get; internal set; }

        /// <summary>
        /// Returns the basis of the preview that was confirmed. A critical tool writes on it and
        /// never on a newer state it read itself, or a change made in between would be lost.
        /// </summary>
        /// <typeparam name="T">The type the tool's preview names as its basis.</typeparam>
        /// <returns>The basis.</returns>
        /// <exception cref="McpToolException">Nothing was confirmed.</exception>
        public T Basis<T>()
        {
            return Confirmed?.Basis is T basis ? basis : throw new McpToolException("The call was not confirmed.");
        }

        /// <summary>
        /// Returns the arguments in one fixed form, without the confirmation: what a
        /// confirmation is bound to.
        /// </summary>
        /// <returns>The arguments as JSON, ordered by name.</returns>
        public string Canonical()
        {
            return JsonSerializer.Serialize(_arguments
                .Where(x => x.Key != ConfirmationName)
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new KeyValuePair<string, JsonElement>(x.Key, x.Value)));
        }

        /// <summary>
        /// Checks the arguments against the declaration of a tool.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <returns>What is wrong, or <see langword="null"/>.</returns>
        public string Check(IMcpTool tool)
        {
            foreach (var (name, value) in _arguments)
            {
                if (name == ConfirmationName && tool.Effect == McpEffect.Critical)
                {
                    if (value.ValueKind != JsonValueKind.String)
                    {
                        return $"The argument '{name}' has to be a text.";
                    }

                    continue;
                }

                if (tool.Parameters.FirstOrDefault(x => x.Name == name) is not { } parameter)
                {
                    return $"The tool '{tool.Name}' has no argument '{name}'.";
                }

                if (!Fits(parameter, value))
                {
                    return $"The argument '{name}' has to be of the type {McpSchema.NameOf(parameter.Type)}"
                        + (parameter.Options is null ? "." : $", one of: {string.Join(", ", parameter.Options)}.");
                }
            }

            return tool.Parameters.FirstOrDefault(x => x.Required && !_arguments.ContainsKey(x.Name)) is { } missing
                ? $"The argument '{missing.Name}' is missing."
                : null;
        }

        /// <summary>
        /// Reads a text.
        /// </summary>
        /// <param name="name">The argument.</param>
        /// <returns>The text, or <see langword="null"/> when it was not given.</returns>
        public string Text(string name)
        {
            return _arguments.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        /// <summary>
        /// Reads a number within bounds.
        /// </summary>
        /// <param name="name">The argument.</param>
        /// <param name="fallback">The number when none was given.</param>
        /// <param name="min">The smallest.</param>
        /// <param name="max">The largest.</param>
        /// <returns>The number.</returns>
        public int Number(string name, int fallback, int min = 0, int max = int.MaxValue)
        {
            return Math.Clamp(_arguments.TryGetValue(name, out var value) && value.TryGetInt32(out var number) ? number : fallback, min, Math.Max(min, max));
        }

        /// <summary>
        /// Reads a switch.
        /// </summary>
        /// <param name="name">The argument.</param>
        /// <param name="fallback">The value when it was not given.</param>
        /// <returns>The value.</returns>
        public bool Flag(string name, bool fallback = false)
        {
            return _arguments.TryGetValue(name, out var value) ? value.ValueKind == JsonValueKind.True : fallback;
        }

        /// <summary>
        /// Reads a list of texts.
        /// </summary>
        /// <param name="name">The argument.</param>
        /// <returns>The texts, without blanks and duplicates.</returns>
        public IReadOnlyList<string> List(string name)
        {
            return _arguments.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().Select(x => x.GetString()?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase)]
                : [];
        }

        /// <summary>
        /// Reads texts by name. A number or a switch is taken as its text, <c>null</c> as empty.
        /// </summary>
        /// <param name="name">The argument.</param>
        /// <returns>The texts.</returns>
        public IReadOnlyDictionary<string, string> Map(string name)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (_arguments.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in value.EnumerateObject())
                {
                    map[entry.Name] = entry.Value.ValueKind switch
                    {
                        JsonValueKind.Null => string.Empty,
                        JsonValueKind.String => entry.Value.GetString(),
                        _ => entry.Value.GetRawText()
                    };
                }
            }

            return map;
        }

        /// <summary>
        /// Determines whether a value is of the type of its argument.
        /// </summary>
        /// <param name="parameter">The argument.</param>
        /// <param name="value">The value.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        private static bool Fits(McpParameter parameter, JsonElement value)
        {
            return parameter.Type switch
            {
                McpType.String => value.ValueKind == JsonValueKind.String && (parameter.Options is null || parameter.Options.Contains(value.GetString())),
                McpType.Integer => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
                McpType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                McpType.Strings => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String),
                McpType.Map => value.ValueKind == JsonValueKind.Object
                    && value.EnumerateObject().All(x => x.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)),
                _ => false
            };
        }
    }
}
