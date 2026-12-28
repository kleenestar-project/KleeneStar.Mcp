using System.Collections.Generic;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// What a tool does to the content.
    /// </summary>
    public enum McpEffect
    {
        /// <summary>
        /// It reads.
        /// </summary>
        Read,

        /// <summary>
        /// It changes content.
        /// </summary>
        Write,

        /// <summary>
        /// It changes content in a way that needs a second, confirmed call: deleting, changing
        /// many objects, deciding an approval.
        /// </summary>
        Critical
    }

    /// <summary>
    /// The type of an argument, as JSON Schema names it.
    /// </summary>
    public enum McpType
    {
        /// <summary>
        /// A text.
        /// </summary>
        String,

        /// <summary>
        /// A whole number.
        /// </summary>
        Integer,

        /// <summary>
        /// True or false.
        /// </summary>
        Boolean,

        /// <summary>
        /// A list of texts.
        /// </summary>
        Strings,

        /// <summary>
        /// Texts by name.
        /// </summary>
        Map
    }

    /// <summary>
    /// An argument of a tool.
    /// </summary>
    /// <param name="Name">The name.</param>
    /// <param name="Type">The type.</param>
    /// <param name="Description">What it means, in English for the model.</param>
    /// <param name="Required">Whether it has to be given.</param>
    /// <param name="Options">The values it takes, or <see langword="null"/> for any.</param>
    public sealed record McpParameter(string Name, McpType Type, string Description, bool Required = false, IReadOnlyList<string> Options = null);

    /// <summary>
    /// What a critical call would do.
    /// </summary>
    /// <param name="Impact">The impact, shown to the caller.</param>
    /// <param name="State">The state it was worked out on. The confirmation is void once it differs.</param>
    /// <param name="Basis">
    /// What the tool writes on once the call is confirmed (<see cref="McpCall.Basis{T}"/>): the
    /// versions of the objects, the version of an approval, the last change of a comment.
    /// </param>
    public sealed record McpPreview(object Impact, string State, object Basis);

    /// <summary>
    /// A tool of the MCP server. Every plugin may ship tools: a <c>public sealed</c> class with a
    /// public parameterless constructor.
    /// </summary>
    /// <remarks>
    /// A tool never changes structure, configuration or administration. It asks the permission
    /// the web interface asks for the same act, and it says so by throwing a
    /// <see cref="McpToolException"/>.
    /// </remarks>
    public interface IMcpTool
    {
        /// <summary>
        /// Gets the name the tool is called by.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets the short title.
        /// </summary>
        string Title { get; }

        /// <summary>
        /// Gets what the tool does, in English for the model.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Gets the scope a token needs.
        /// </summary>
        string Scope { get; }

        /// <summary>
        /// Gets what the tool does to the content.
        /// </summary>
        McpEffect Effect { get; }

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        IReadOnlyList<McpParameter> Parameters { get; }

        /// <summary>
        /// Works out what a critical call would do, without doing it.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview, or <see langword="null"/> for a tool that is not critical.</returns>
        McpPreview Preview(McpCall call);

        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer, serialized as JSON.</returns>
        object Run(McpCall call);
    }

    /// <summary>
    /// The base of the shipped tools.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="title">The title.</param>
    /// <param name="description">The description.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="parameters">The arguments.</param>
    public abstract class McpTool(string name, string title, string description, string scope, McpEffect effect, params McpParameter[] parameters) : IMcpTool
    {
        /// <summary>
        /// Gets the name the tool is called by.
        /// </summary>
        public string Name { get; } = name;

        /// <summary>
        /// Gets the short title.
        /// </summary>
        public string Title { get; } = title;

        /// <summary>
        /// Gets what the tool does.
        /// </summary>
        public string Description { get; } = description;

        /// <summary>
        /// Gets the scope a token needs.
        /// </summary>
        public string Scope { get; } = scope;

        /// <summary>
        /// Gets what the tool does to the content.
        /// </summary>
        public McpEffect Effect { get; } = effect;

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        public IReadOnlyList<McpParameter> Parameters { get; } = parameters;

        /// <summary>
        /// Works out what a critical call would do, without doing it.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview, or <see langword="null"/>.</returns>
        public virtual McpPreview Preview(McpCall call)
        {
            return null;
        }

        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public abstract object Run(McpCall call);
    }

    /// <summary>
    /// The scopes of the tools.
    /// </summary>
    public static class McpScopes
    {
        /// <summary>
        /// Reading content.
        /// </summary>
        public const string ReadContent = "read:tickets";

        /// <summary>
        /// Changing content.
        /// </summary>
        public const string WriteContent = "write:tickets";

        /// <summary>
        /// Reading workflow definitions.
        /// </summary>
        public const string ReadWorkflows = "read:workflows";

        /// <summary>
        /// Reading forms.
        /// </summary>
        public const string ReadForms = "read:forms";

        /// <summary>
        /// Reading the rest of the structure and configuration.
        /// </summary>
        public const string ReadStructure = "read:structure";
    }
}
