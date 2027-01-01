using KleeneStar.Core;
using KleeneStar.Mcp.WebManager;
using KleeneStar.Mcp.WebMcp;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebLog;

namespace KleeneStar.Mcp
{
    /// <summary>
    /// The plugin's managers and settings, reached like the core's on <see cref="CoreHub"/>.
    /// </summary>
    public static class McpHub
    {
        private static McpToolManager _toolManager;

        /// <summary>
        /// Gets or sets the component hub; the core's when not set.
        /// </summary>
        public static IComponentHub ComponentHub { get; internal set; }

        /// <summary>
        /// Gets or sets the log, or <see langword="null"/>.
        /// </summary>
        public static ILog Log { get; internal set; }

        /// <summary>
        /// Gets the catalog of tools and of the configuration other plugins let read.
        /// </summary>
        public static IMcpToolManager ToolManager => _toolManager ??= (ComponentHub ?? CoreHub.ComponentHub)?.GetComponentManager<McpToolManager>();

        /// <summary>
        /// Gets the count of the requests of each access token.
        /// </summary>
        public static McpRateLimiter RateLimiter { get; internal set; } = new();

        /// <summary>
        /// Gets or sets the settings; the defaults until the plugin read them.
        /// </summary>
        public static McpSettings Settings { get; set; } = new();
    }
}
