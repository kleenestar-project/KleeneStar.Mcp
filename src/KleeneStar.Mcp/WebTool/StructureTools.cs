using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebPermission;
using KleeneStar.Core.WebPermissions;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebIndex.Queries;

namespace KleeneStar.Mcp.WebTool
{
    /// <summary>
    /// Lists the workspaces the caller may read.
    /// </summary>
    public sealed class ListWorkspacesTool() : McpTool
    (
        "list_workspaces",
        "List workspaces",
        "Lists the workspaces the caller may read, with their keys.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        McpContent.LimitParameter,
        McpContent.OffsetParameter
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            return McpContent.Page(call, CoreHub.WorkspaceManager.GetWorkspaces(ContentVisibility.Restrict(new Query<Workspace>()))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(), x => new { key = x.Key, name = x.Name, description = McpContent.Plain(x.Description), state = x.State, access = x.AccessModifier, @abstract = x.Abstract });
        }
    }

    /// <summary>
    /// Lists the classes of a workspace.
    /// </summary>
    public sealed class ListClassesTool() : McpTool
    (
        "list_classes",
        "List classes",
        "Lists the classes of a workspace: the types its objects have.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        McpContent.LimitParameter,
        McpContent.OffsetParameter
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            return McpContent.Page(call, McpContent.Classes(McpContent.Workspace(call.Text("workspace"))), x => new
            {
                name = x.Name,
                kind = x.Kind,
                description = McpContent.Plain(x.Description),
                state = x.State,
                @abstract = x.IsAbstract,
                mayCreate = !x.IsAbstract && x.State == ClassState.Active && ContentAuthorization.MayCreateIn(x.Id, call.Request)
            });
        }
    }

    /// <summary>
    /// Describes a class.
    /// </summary>
    public sealed class GetClassTool() : McpTool
    (
        "get_class",
        "Read class",
        "Describes a class: its fields with types, options and rules, its statuses, the classes allowed beneath it and the security levels the caller may set. Read it before creating or changing objects.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of the class.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @class = McpContent.Class(call);

            return new
            {
                name = @class.Name,
                kind = @class.Kind,
                description = McpContent.Plain(@class.Description),
                fields = ClassFields.Active(@class.Id).Select(x => new
                {
                    name = x.Name,
                    label = x.DisplayName,
                    type = x.FieldType,
                    description = McpContent.Plain(x.Description),
                    help = x.HelpText,
                    required = x.Required,
                    unique = x.Unique,
                    multiple = x.Cardinality == FieldCardinality.Multiple,
                    options = x.Options is { Count: > 0 } ? x.Options : null
                }).ToList(),
                statuses = CoreHub.StatusManager.GetStatuses(new ClassIdParameter(@class.Id)).Where(x => x.State == StatusState.Active).Select(x => x.Name).ToList(),
                children = (CoreHub.ClassManager.GetClass(@class.Id)?.AllowedChildren ?? []).Select(x => x.Name).ToList(),
                securityLevels = CoreHub.SecurityLevelManager.GetAssignableSecurityLevels(@class.Id, call.IdentityId).Select(x => x.Name).ToList()
            };
        }
    }

    /// <summary>
    /// Reads the workflows of a class.
    /// </summary>
    public sealed class GetWorkflowsTool() : McpTool
    (
        "get_workflows",
        "Read workflows",
        "Reads the workflows of a class: statuses, transitions, guards and validators. For administrators of the class, as in the web interface.",
        McpScopes.ReadWorkflows,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of the class.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @class = McpContent.Class(call);

            McpContent.Demand(ContentAuthorization.MayAdminister(@class.Id, call.Request));

            return new
            {
                items = CoreHub.WorkflowManager.GetWorkflows(new ClassIdParameter(@class.Id)).ToList().Select(x => CoreHub.WorkflowManager.GetWorkflowWithStructure(x.Id)).Where(x => x is not null).Select(workflow =>
                {
                    var statuses = (workflow.Statuses ?? []).ToDictionary(x => x.Id, x => x.Name);

                    return new
                    {
                        name = workflow.Name,
                        description = McpContent.Plain(workflow.Description),
                        state = workflow.State,
                        statuses = (workflow.WorkflowStatuses ?? []).Select(x => new { name = statuses.GetValueOrDefault(x.StatusId), start = x.IsStart, end = x.IsEnd }).ToList(),
                        transitions = (workflow.Transitions ?? []).Select(x => new
                        {
                            name = x.Name,
                            from = statuses.GetValueOrDefault(x.SourceId),
                            to = statuses.GetValueOrDefault(x.TargetId),
                            state = x.State,
                            guard = x.GuardExpression,
                            validator = x.ValidatorExpression,
                            postFunctions = x.PostFunctionKeys
                        }).ToList()
                    };
                }).ToList()
            };
        }
    }

    /// <summary>
    /// Reads the forms of a class.
    /// </summary>
    public sealed class GetFormsTool() : McpTool
    (
        "get_forms",
        "Read forms",
        "Reads the forms of a class with their tabs, groups and fields. For administrators of the class, as in the web interface.",
        McpScopes.ReadForms,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of the class.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @class = McpContent.Class(call);

            McpContent.Demand(ContentAuthorization.MayAdminister(@class.Id, call.Request));

            var fields = ClassFields.All(@class.Id).ToDictionary(x => x.Id, x => x.Name);

            object Element(FormElement element) => element switch
            {
                FormFieldRefElement x => new { field = fields.GetValueOrDefault(x.FieldId), label = x.LabelOverride, required = x.RequiredOverride, help = x.HelpOverride },
                FormGroupElement x => new { group = x.Label, layout = x.Layout, elements = (x.Children ?? []).OrderBy(c => c.Position).Select(Element).ToList() },
                _ => new { type = element.GetType().Name }
            };

            return new
            {
                items = CoreHub.FormManager.GetForms(new ClassIdParameter(@class.Id)).ToList().Select(x => CoreHub.FormManager.GetFormWithStructure(x.Id)).Where(x => x is not null).Select(x => new
                {
                    name = x.Name,
                    type = x.FormType,
                    state = x.State,
                    description = McpContent.Plain(x.Description),
                    tabs = (x.Tabs ?? []).OrderBy(t => t.Position).Select(t => new
                    {
                        name = t.Name,
                        elements = (t.Elements ?? []).Where(e => e.ParentElementId is null).OrderBy(e => e.Position).Select(Element).ToList()
                    }).ToList()
                }).ToList()
            };
        }
    }

    /// <summary>
    /// Lists the service level agreements of a class.
    /// </summary>
    public sealed class ListSlasTool() : McpTool
    (
        "list_slas",
        "List SLAs",
        "Lists the service level agreements of a class with their targets, scope and escalations. For administrators of the class, as in the web interface.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of the class.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @class = McpContent.Class(call);

            McpContent.Demand(ContentAuthorization.MayAdminister(@class.Id, call.Request));

            return new
            {
                items = CoreHub.SlaManager.GetSlas(@class.Id).ToList().Select(x => CoreHub.SlaManager.GetSla(x.Id) ?? x).Select(x => new
                {
                    name = x.Name,
                    description = McpContent.Plain(x.Description),
                    state = x.State,
                    priority = x.Priority,
                    owner = McpContent.Name(x.OwnerId),
                    pauseOn = x.PauseOn,
                    targets = (x.Targets ?? []).Select(t => new { name = t.Name, kind = t.Kind, value = t.TargetValue, unit = t.Unit }).ToList(),
                    scope = (x.Scope ?? []).Select(s => new { rule = s.RuleType, value = s.Value }).ToList(),
                    escalations = (x.Escalations ?? []).OrderBy(e => e.Level).Select(e => new { level = e.Level, after = e.AfterValue, unit = e.Unit, notify = e.Notify }).ToList()
                }).ToList()
            };
        }
    }

    /// <summary>
    /// Lists the relation types.
    /// </summary>
    public sealed class ListRelationTypesTool() : McpTool
    (
        "list_relation_types",
        "List relation types",
        "Lists the active types two objects can be related by. The key is what add_relation takes.",
        McpScopes.ReadStructure,
        McpEffect.Read
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            return new
            {
                items = CoreHub.ObjectRelationTypeManager.GetRelationTypes().Where(x => x.Active).OrderBy(x => x.Order).ThenBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => new { key = x.Key, label = McpContent.Translate(call, x.Label), inverseLabel = McpContent.Translate(call, x.InverseLabel), symmetric = x.Symmetric, effect = x.Effect, cardinality = x.Cardinality, description = McpContent.Translate(call, x.Description) }).ToList()
            };
        }
    }

    /// <summary>
    /// Lists the accounts.
    /// </summary>
    public sealed class ListUsersTool() : McpTool
    (
        "list_users",
        "List users",
        "Lists the active accounts by name, for assigning. Administrators also see user names, addresses, states and groups. Credentials are never returned.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("text", McpType.String, "Words the name has to contain."),
        McpContent.LimitParameter,
        McpContent.OffsetParameter
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var administrator = AccountAuthorization.IsAdministrator(call.IdentityId);

            // a customer's account sees no directory of the service team
            McpContent.Demand(administrator || CoreHub.IdentityManager.GetIdentity(call.IdentityId) is { TenantId: null });

            var text = call.Text("text")?.Trim() ?? string.Empty;

            return McpContent.Page(call, CoreHub.IdentityManager.GetIdentities(new Query<Identity>())
                .Where(x => administrator || (x.State == IdentityState.Active && x.TenantId is null))
                .Where(x => x.Name?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true)
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(), x => administrator
                    ? new
                    {
                        id = x.Id,
                        name = x.Name,
                        userName = x.UserName,
                        email = x.Email,
                        state = x.State,
                        department = x.Department,
                        position = x.Position,
                        groups = (x.GroupMemberships ?? []).Select(m => m.Group?.Name).Where(m => m is not null).ToList()
                    }
                    : new { id = x.Id, name = x.Name });
        }
    }

    /// <summary>
    /// Lists the groups.
    /// </summary>
    public sealed class ListGroupsTool() : McpTool
    (
        "list_groups",
        "List groups",
        "Lists the groups with their members. For administrators, as in the web interface.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        McpContent.LimitParameter,
        McpContent.OffsetParameter
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            McpContent.Demand(AccountAuthorization.IsAdministrator(call.IdentityId));

            var members = CoreHub.IdentityManager.GetIdentities(new Query<Identity>())
                .SelectMany(x => (x.GroupMemberships ?? []).Where(m => m.Group is not null).Select(m => (m.Group.Id, x.Name)))
                .ToLookup(x => x.Id, x => x.Name);

            return McpContent.Page(call, CoreHub.GroupManager.GetGroups(new Query<Group>()).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                x => new { name = x.Name, description = McpContent.Plain(x.Description), state = x.State, members = members[x.Id].OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList() });
        }
    }

    /// <summary>
    /// Lists the grants on a workspace or class.
    /// </summary>
    public sealed class ListPermissionsTool() : McpTool
    (
        "list_permissions",
        "List permissions",
        "Lists which group, organization or account holds which policy on a workspace, or on one of its classes. For those who may manage these permissions.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of a class, for its own grants.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var workspace = McpContent.Workspace(call.Text("workspace"));
            var @class = call.Text("class") is { Length: > 0 } ? McpContent.Class(call) : null;

            McpContent.Demand(@class is null
                ? PageAuthorization.IsGranted(call.Request, typeof(WorkspaceManageProfilesPermission), PageAuthorization.ChainOf(workspace))
                : PageAuthorization.IsGranted(call.Request, typeof(ClassManagePermissionsPermission), PageAuthorization.ChainOf(@class)));

            return new
            {
                owner = McpContent.Name(workspace.OwnerId ?? workspace.CreatorId),
                items = CoreHub.PermissionManager.GetAssignments(@class is null ? PermissionScope.Workspace : PermissionScope.Class, (@class?.Id ?? workspace.Id).ToString()).ToList()
                    .Select(x => (Grant: x, Holder: GrantHolder.Find(x.HolderId)))
                    .Select(x => new { holder = x.Holder?.Name, kind = x.Holder?.Kind.ToString().ToLowerInvariant(), policy = x.Grant.Policy }).ToList()
            };
        }
    }

    /// <summary>
    /// Reads the configuration other plugins offer.
    /// </summary>
    public sealed class ReadConfigurationTool() : McpTool
    (
        "read_configuration",
        "Read configuration",
        "Reads configuration that installed plugins offer for a workspace, for example its automations. Without 'source' it lists what is available.",
        McpScopes.ReadStructure,
        McpEffect.Read,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("source", McpType.String, "The key of the configuration to read.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var workspace = McpContent.Workspace(call.Text("workspace"));
            var sources = McpHub.ToolManager.Sources;

            if (call.Text("source") is not { Length: > 0 } key)
            {
                return new { sources = sources.Select(x => new { key = x.Key, description = x.Description }).ToList() };
            }

            var source = sources.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) ?? throw new McpToolException($"There is no configuration '{key}'.");
            var items = source.Read(workspace, call.Request);

            McpContent.Demand(items is not null);

            return new { source = source.Key, items };
        }
    }
}
