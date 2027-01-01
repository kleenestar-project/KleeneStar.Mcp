using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// The settings of the MCP server, read from <c>Plugins:kleenestar.mcp</c>.
    /// </summary>
    public sealed class McpSettings
    {
        /// <summary>
        /// Gets or sets a value indicating whether the server answers at all.
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether the tools that change content exist. Off
        /// until the installation turns it on.
        /// </summary>
        public bool AllowWrites { get; set; }

        /// <summary>
        /// Gets or sets the web origins whose pages may call the server. A client that is no
        /// web page sends no origin and is not judged by it.
        /// </summary>
        public List<string> AllowedOrigins { get; set; } = [];

        /// <summary>
        /// Gets or sets the most entries one answer lists.
        /// </summary>
        public int MaxPageSize { get; set; } = 100;

        /// <summary>
        /// Gets or sets the most objects one bulk change takes.
        /// </summary>
        public int MaxBulk { get; set; } = 50;

        /// <summary>
        /// Gets or sets the largest attachment read or written, in kilobytes.
        /// </summary>
        public int MaxAttachmentKilobytes { get; set; } = 5120;

        /// <summary>
        /// Gets or sets the most requests one access token may send within a minute; 0 for any
        /// number. Every message counts, whatever it asks for.
        /// </summary>
        public int MaxRequestsPerMinute { get; set; } = 120;

        /// <summary>
        /// Gets the largest message accepted, in bytes: an attachment in Base64 and its envelope.
        /// </summary>
        public long MaxBodyBytes => (Math.Max(0, MaxAttachmentKilobytes) * 1024L * 4 / 3) + (256 * 1024);

        /// <summary>
        /// Determines whether a page of an origin may call the server.
        /// </summary>
        /// <param name="origin">The origin of the request, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> without an origin, or when it is listed.</returns>
        public bool AllowsOrigin(string origin)
        {
            return string.IsNullOrEmpty(origin)
                || (AllowedOrigins ?? []).Any(x => string.Equals(x?.Trim().TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Reads the settings from the plugin settings.
        /// </summary>
        /// <param name="pluginSettings">The plugin settings, or null.</param>
        /// <returns>The settings; the defaults where a value is missing.</returns>
        public static McpSettings From(IConfiguration pluginSettings)
        {
            var settings = new McpSettings();

            pluginSettings?.Bind(settings);

            return settings;
        }
    }
}
