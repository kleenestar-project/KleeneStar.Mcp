using KleeneStar.Core;
using KleeneStar.Mcp.WebMcp;
using WebExpress.WebCore;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace KleeneStar.Mcp
{
    /// <summary>
    /// Plugin entry point of the MCP server: AI clients read and maintain the content of
    /// KleeneStar through the Model Context Protocol, as the owner of a personal access token.
    /// Structure, configuration and administration can be read and never changed - there is no
    /// tool for it.
    /// </summary>
    [Name("kleenestar.mcp:plugin.name")]
    [Description("kleenestar.mcp:plugin.description")]
    [Icon("/assets/img/kleenestar.mcp.svg")]
    [Application<KleeneStarApplication>()]
    [Dependency("webexpress.webapp")]
    [Dependency("kleenestar.core")]
    public sealed class KleeneStarPlugin : IPlugin
    {
        /// <summary>
        /// Initializes a new instance of the class. Invoked by WebExpress via reflection.
        /// </summary>
        /// <param name="pluginContext">The plugin context, for the settings.</param>
        /// <param name="httpServerContext">The server context, for the log.</param>
        /// <param name="componentHub">The component hub the plugin's managers are resolved from.</param>
        public KleeneStarPlugin(IPluginContext pluginContext, IHttpServerContext httpServerContext, IComponentHub componentHub)
        {
            McpHub.Settings = McpSettings.From(pluginContext?.Settings);
            McpHub.Log = httpServerContext?.Log;
            McpHub.ComponentHub = componentHub;
        }

        /// <summary>
        /// Starts the plugin; it works on request only.
        /// </summary>
        public void Run()
        {
        }

        /// <summary>
        /// Releases the plugin.
        /// </summary>
        public void Dispose()
        {
        }
    }
}
