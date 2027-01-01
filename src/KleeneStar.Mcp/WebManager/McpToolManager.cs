using KleeneStar.Core.WebContent;
using KleeneStar.Core.WebStructure;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Mcp.WebTool;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using WebExpress.WebCore;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace KleeneStar.Mcp.WebManager
{
    /// <summary>
    /// The open catalog of the tools: every <b>public sealed</b> <see cref="IMcpTool"/> with a
    /// public parameterless constructor of every plugin, every <see cref="IStructureSource"/>, and
    /// every <see cref="IObjectKindCreator"/>, which becomes the tool <c>create_{kind}</c>.
    /// </summary>
    public sealed class McpToolManager : IMcpToolManager
    {
        private readonly PluginTypeCatalog<IMcpTool> _tools = new(x => x.Name);
        private readonly PluginTypeCatalog<IStructureSource> _sources = new(x => x.Key);
        private readonly PluginTypeCatalog<IObjectKindCreator> _creators = new(x => x.Kind);

        /// <summary>
        /// Initializes a new instance of the class. Invoked by WebExpress via reflection.
        /// </summary>
        /// <param name="componentHub">The component hub.</param>
        /// <param name="httpServerContext">The server context.</param>
        [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Used via reflection.")]
        private McpToolManager(IComponentHub componentHub, IHttpServerContext httpServerContext)
        {
            if (componentHub?.PluginManager is not null)
            {
                _tools.Attach(componentHub, httpServerContext);
                _sources.Attach(componentHub, httpServerContext);
                _creators.Attach(componentHub, httpServerContext);
            }
            else
            {
                // without a plugin manager (a test fixture) the manager knows its own assembly's items
                _tools.Collect(typeof(McpToolManager).Assembly);
            }
        }

        /// <summary>
        /// Gets every tool, ordered by name. A tool a plugin ships itself stands before the one
        /// made for a kind.
        /// </summary>
        public IReadOnlyList<IMcpTool> Tools => [.. _tools.Items
            .Concat(_creators.Items.Select(x => new CreateKindTool(x)))
            .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Name, StringComparer.Ordinal)];

        /// <summary>
        /// Gets the configuration other plugins let read, ordered by key.
        /// </summary>
        public IReadOnlyList<IStructureSource> Sources => [.. _sources.Items.OrderBy(x => x.Key, StringComparer.Ordinal)];

        /// <summary>
        /// Returns a tool.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The tool, or <see langword="null"/>.</returns>
        public IMcpTool GetTool(string name)
        {
            return string.IsNullOrWhiteSpace(name)
                ? null
                : _tools.Find(name) ?? Tools.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Registers a source that is no type of its own.
        /// </summary>
        /// <param name="source">The source.</param>
        public void Register(IStructureSource source)
        {
            _sources.Register(source);
        }

        /// <summary>
        /// Registers a creator that is no type of its own.
        /// </summary>
        /// <param name="creator">The creator.</param>
        public void Register(IObjectKindCreator creator)
        {
            _creators.Register(creator);
        }

        /// <summary>
        /// Stops following the plugins.
        /// </summary>
        public void Dispose()
        {
            _tools.Dispose();
            _sources.Dispose();
            _creators.Dispose();
        }
    }
}
