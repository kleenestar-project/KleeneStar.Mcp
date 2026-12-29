using KleeneStar.Core.WebStructure;
using KleeneStar.Mcp.WebMcp;
using System.Collections.Generic;
using WebExpress.WebCore.WebComponent;

namespace KleeneStar.Mcp.WebManager
{
    /// <summary>
    /// The open catalog of what the MCP server offers.
    /// </summary>
    public interface IMcpToolManager : IComponentManager
    {
        /// <summary>
        /// Gets every tool, ordered by name: those of the plugins, and one for every kind of
        /// object a plugin lets create.
        /// </summary>
        IReadOnlyList<IMcpTool> Tools { get; }

        /// <summary>
        /// Gets the configuration other plugins let read, ordered by key.
        /// </summary>
        IReadOnlyList<IStructureSource> Sources { get; }

        /// <summary>
        /// Returns a tool.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The tool, or <see langword="null"/>.</returns>
        IMcpTool GetTool(string name);
    }
}
