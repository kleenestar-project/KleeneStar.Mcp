using KleeneStar.Core;
using KleeneStar.Core.WebPermission;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Core.WebSettingPage;
using KleeneStar.Mcp.WebMcp;
using System.Globalization;
using WebExpress.WebApp.WebScope;
using WebExpress.WebApp.WebSettingPage;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebCore.WebSettingPage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Mcp.WWW.Settings.Mcp
{
    /// <summary>
    /// The settings page of the MCP server, in the system settings: whether it answers, its
    /// address, whether changes are allowed, the limits and the tools on offer.
    /// </summary>
    /// <remarks>
    /// The server is configured in the settings file or by environment variables; the page
    /// shows the configuration rather than editing it.
    /// </remarks>
    [Title("kleenestar.mcp:mcp.title")]
    [WebIcon<IconPlug>]
    [SettingGroup<SettingGroupSystemGeneral>()]
    [SettingSection(SettingSection.Secondary)]
    [Policy<global::WebExpress.WebCore.WebPolicies.AuthenticatedAccessPolicy>]
    [Scope<IScopeAdmin>]
    public sealed class Index : ISettingPage<VisualTreeWebAppSetting>, IScopeAdmin
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Index()
        {
        }

        /// <summary>
        /// Processing of the resource.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        public void Process(IRenderContext renderContext, VisualTreeWebAppSetting visualTree)
        {
            if (!AccountAuthorization.IsAdministrator(renderContext?.Request))
            {
                throw PageAuthorization.Refuse();
            }

            string Translate(string key) => I18N.Translate(renderContext, "kleenestar.mcp:" + key);

            var settings = McpHub.Settings;
            var panel = visualTree.Content.MainPanel;
            var address = CoreHub.GetUri<global::KleeneStar.Mcp.WWW.Api._1_.Mcp.Index>()?.ToString() ?? "-";
            var origins = settings.AllowedOrigins is { Count: > 0 } allowed ? string.Join(", ", allowed) : Translate("mcp.origins.none");

            string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

            panel.AddPrimary(new ControlText()
            {
                Text = _ => Translate("mcp.description"),
                Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two)
            });

            if (settings.Enabled && settings.AllowWrites)
            {
                panel.AddPrimary(new ControlAlert("kleenestar-mcp-writes")
                {
                    Text = _ => Translate("mcp.writes.warning"),
                    BackgroundColor = _ => new PropertyColorBackgroundAlert(TypeColorBackgroundAlert.Warning),
                    Dismissibility = _ => TypeDismissibilityAlert.None
                });
            }

            var configuration = new ControlTable() { Striped = _ => TypeStripedTable.Row }
                .AddColumn(Translate("mcp.setting"))
                .AddColumn(Translate("mcp.value"));

            void Row(string key, string value)
            {
                var label = Translate(key);

                configuration.AddRow(new ControlTableCell() { Text = _ => label }, new ControlTableCell() { Text = _ => value });
            }

            Row("mcp.state", Translate(settings.Enabled ? "mcp.on" : "mcp.off"));
            Row("mcp.address", address);
            Row("mcp.writes", Translate(settings.AllowWrites ? "mcp.on" : "mcp.off"));
            Row("mcp.origins", origins);
            Row("mcp.ratelimit", settings.MaxRequestsPerMinute > 0 ? Number(settings.MaxRequestsPerMinute) : Translate("mcp.ratelimit.none"));
            Row("mcp.pagesize", Number(settings.MaxPageSize));
            Row("mcp.bulk", Number(settings.MaxBulk));
            Row("mcp.attachment", Number(settings.MaxAttachmentKilobytes) + " KB");
            panel.AddPrimary(configuration);

            panel.AddPrimary(new ControlText()
            {
                Text = _ => Translate("mcp.configure"),
                TextColor = _ => new PropertyColorText(TypeColorText.Secondary),
                Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two)
            });

            panel.AddPrimary(new ControlLink("kleenestar-mcp-audit")
            {
                Text = _ => Translate("mcp.audit"),
                Icon = _ => new IconClipboardList(),
                Uri = _ => CoreHub.GetUri<global::KleeneStar.Core.WWW.Settings.Audit.Index>()
            });

            panel.AddPrimary(new ControlText()
            {
                Text = _ => Translate("mcp.tools"),
                Format = _ => TypeFormatText.H5,
                Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.None, PropertySpacing.Space.None, PropertySpacing.Space.Four, PropertySpacing.Space.Two)
            });

            var tools = new ControlTable() { Striped = _ => TypeStripedTable.Row }
                .AddColumn(Translate("mcp.tool"))
                .AddColumn(Translate("mcp.tool.effect"))
                .AddColumn(Translate("mcp.tool.scope"))
                .AddColumn(Translate("mcp.tool.available"));

            foreach (var tool in McpHub.ToolManager.Tools)
            {
                var name = tool.Name;
                var effect = Translate("mcp.effect." + tool.Effect.ToString().ToLowerInvariant());
                var scope = tool.Scope;
                var available = Translate(settings.Enabled && McpServer.IsAvailable(tool) ? "mcp.on" : "mcp.off");

                tools.AddRow
                (
                    new ControlTableCell() { Text = _ => name },
                    new ControlTableCell() { Text = _ => effect },
                    new ControlTableCell() { Text = _ => scope },
                    new ControlTableCell() { Text = _ => available }
                );
            }

            panel.AddPrimary(tools);
        }
    }
}
