using System.Collections.Generic;
using System.Linq;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// Describes the tools the way the protocol lists them.
    /// </summary>
    public static class McpSchema
    {
        /// <summary>
        /// Describes a tool.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <returns>The entry of <c>tools/list</c>.</returns>
        public static object Describe(IMcpTool tool)
        {
            var properties = tool.Parameters.ToDictionary(x => x.Name, Describe);

            if (tool.Effect == McpEffect.Critical)
            {
                properties[McpCall.ConfirmationName] = new Dictionary<string, object>
                {
                    ["type"] = "string",
                    ["description"] = "The confirmation a first call without this argument returned. Show the impact to the user and ask before calling again with it."
                };
            }

            return new Dictionary<string, object>
            {
                ["name"] = tool.Name,
                ["title"] = tool.Title,
                ["description"] = tool.Effect == McpEffect.Critical
                    ? tool.Description + " Two steps: the first call changes nothing and returns the impact with a confirmation; the same call with that confirmation carries it out."
                    : tool.Description,
                ["inputSchema"] = new Dictionary<string, object>
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = tool.Parameters.Where(x => x.Required).Select(x => x.Name).ToArray(),
                    ["additionalProperties"] = false
                },
                ["annotations"] = new Dictionary<string, object>
                {
                    ["title"] = tool.Title,
                    ["readOnlyHint"] = tool.Effect == McpEffect.Read,
                    ["destructiveHint"] = tool.Effect == McpEffect.Critical,
                    ["idempotentHint"] = tool.Effect == McpEffect.Read,
                    ["openWorldHint"] = false
                }
            };
        }

        /// <summary>
        /// Returns the JSON Schema name of a type.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The name.</returns>
        public static string NameOf(McpType type)
        {
            return type switch
            {
                McpType.Integer => "integer",
                McpType.Boolean => "boolean",
                McpType.Strings => "array",
                McpType.Map => "object",
                _ => "string"
            };
        }

        /// <summary>
        /// Describes an argument.
        /// </summary>
        /// <param name="parameter">The argument.</param>
        /// <returns>Its schema.</returns>
        private static object Describe(McpParameter parameter)
        {
            var schema = new Dictionary<string, object>
            {
                ["type"] = NameOf(parameter.Type),
                ["description"] = parameter.Description
            };

            if (parameter.Options is not null)
            {
                schema["enum"] = parameter.Options;
            }

            if (parameter.Type == McpType.Strings)
            {
                schema["items"] = new Dictionary<string, object> { ["type"] = "string" };
            }

            if (parameter.Type == McpType.Map)
            {
                schema["additionalProperties"] = new Dictionary<string, object> { ["type"] = new[] { "string", "number", "boolean", "null" } };
            }

            return schema;
        }
    }
}
