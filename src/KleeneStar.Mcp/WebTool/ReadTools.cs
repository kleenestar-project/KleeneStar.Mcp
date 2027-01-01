using KleeneStar.Core;
using KleeneStar.Core.WebApproval;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebDashboard;
using KleeneStar.Core.WebManager;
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
    /// Finds objects across the workspaces the caller may read.
    /// </summary>
    public sealed class SearchObjectsTool() : McpTool
    (
        "search_objects",
        "Search objects",
        "Finds objects by a WQL query, by a saved search or by words in the summary. WQL examples: Assignee = 'Max', Summary ~ 'login', ~ 'login' (any text of the object, best matches first), State = 'Open', isOpen() or isDone() (not finished or finished, whatever the state is called), hasLabel('urgent'), slaBreached() or slaAtRisk() (a service level is missed or about to be), linkedTo('DEV-1'), order by Updated desc. Archived objects are left out.",
        McpScopes.ReadContent,
        McpEffect.Read,
        new McpParameter("wql", McpType.String, "A WQL condition."),
        new McpParameter("savedSearch", McpType.String, "The id of a saved search from list_saved_searches, instead of wql."),
        new McpParameter("text", McpType.String, "Words the summary has to contain."),
        new McpParameter("workspace", McpType.String, "The key of a workspace to stay in."),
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
            var wql = call.Text("wql");

            if (call.Text("savedSearch") is { } id)
            {
                var search = Guid.TryParse(id, out var searchId) ? CoreHub.SavedSearchManager.GetSavedSearch(searchId) : null;

                if (search?.State != SavedSearchState.Active || !CoreHub.SavedSearchManager.IsGranted(search, call.IdentityId, typeof(SavedSearchReadPermission)))
                {
                    throw new McpToolException($"There is no saved search '{id}'.");
                }

                wql = search.Query;
            }

            var context = new DashboardWidgetContext
            {
                Request = call.Request,
                IdentityId = call.IdentityId,
                Workspaces = call.Text("workspace") is { Length: > 0 } key
                    ? [McpContent.Workspace(key)]
                    : [.. CoreHub.WorkspaceManager.GetWorkspaces(ContentVisibility.Restrict(new Query<Workspace>())).Where(x => x.State == WorkspaceState.Active)]
            };
            var query = context.Objects(wql, out var error, x => x.Updated) ?? throw new McpToolException($"The WQL query is not valid: {error}");

            foreach (var word in (call.Text("text") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                query = query.WhereContainsIgnoreCase(x => x.Summary, word);
            }

            var total = CoreHub.ObjectManager.CountObjects(query);
            var offset = call.Number("offset", 0);
            var items = McpContent.Rows([.. CoreHub.ObjectManager.GetObjects(query.WithPaging(offset, McpContent.Limit(call)))]);

            return new { total, offset, items, more = offset + items.Count < total };
        }
    }

    /// <summary>
    /// Reads one object with its fields.
    /// </summary>
    public sealed class GetObjectTool() : McpTool
    (
        "get_object",
        "Read object",
        "Reads one object: summary, description, field values, tags, parent, children, the transitions the caller may execute, and the 'version' a change has to name.",
        McpScopes.ReadContent,
        McpEffect.Read,
        McpContent.ObjectParameter
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            // the version is read before the content: a change in between makes the next write fail
            // rather than overwrite what was not seen
            var id = McpContent.Object(call.Text("object")).Id;
            var version = CoreHub.CommitManager.GetHeadNumber(id);
            var @object = CoreHub.ObjectManager.GetObject(id) ?? throw new McpToolException("The object does not exist.");
            var values = CoreHub.ValueManager.GetValues(id).GroupBy(x => x.FieldId).ToDictionary(x => x.Key, x => x.First().Data);
            var fields = new Dictionary<string, string>();

            foreach (var field in ClassFields.Active(@object.ClassId))
            {
                fields[field.Name] = McpContent.Value(field, values.GetValueOrDefault(field.Id)) ?? string.Empty;
            }

            return new
            {
                key = @object.Key,
                version,
                summary = @object.Summary,
                description = McpContent.Plain(@object.Description),
                descriptionIsFormatted = ProseText.IsDocument(@object.Description) || WorkbookText.IsWorkbook(@object.Description),
                @class = CoreHub.ClassManager.GetClass(@object.ClassId)?.Name,
                kind = @object.Kind,
                workspace = CoreHub.WorkspaceManager.GetWorkspace(@object.WorkspaceId)?.Key,
                state = @object.State,
                assignee = McpContent.Name(@object.AssigneeId),
                creator = McpContent.Name(@object.CreatorId),
                created = McpContent.Moment(@object.Created),
                updated = McpContent.Moment(@object.Updated),
                securityLevel = @object.SecurityLevelId is { } level ? CoreHub.SecurityLevelManager.GetSecurityLevel(level)?.Name : null,
                fields,
                tags = CoreHub.ObjectTagManager.GetTags(id).Select(x => x.Name).ToList(),
                parent = @object.ParentId is { } parentId ? CoreHub.ObjectManager.GetObject(parentId)?.Key : null,
                children = CoreHub.ObjectManager.GetChildren(id).Select(x => new { key = x.Key, summary = x.Summary }).OrderBy(x => x.key, StringComparer.OrdinalIgnoreCase).Take(McpHub.Settings.MaxPageSize).ToList(),
                transitions = ContentAuthorization.MayWrite(@object, call.Request, typeof(TransitionExecutePermission))
                    ? TransitionObjectTool.Offered(@object, call.IdentityId).Select(x => new { field = x.Field.Name, status = x.Target.Name }).ToList()
                    : null,
                uri = CoreHub.ApplicationContext is null ? null : CoreHub.ObjectKindManager.ResolveDetailUri(@object)?.ToString()
            };
        }
    }

    /// <summary>
    /// Reads the comments of an object.
    /// </summary>
    public sealed class ListCommentsTool() : McpTool
    (
        "list_comments",
        "Read comments",
        "Reads the comments of an object, oldest first. A reply names the comment it answers in 'replyTo'. Internal comments are listed only for the service team.",
        McpScopes.ReadContent,
        McpEffect.Read,
        McpContent.ObjectParameter,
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
            var @object = McpContent.Object(call.Text("object"));

            return McpContent.Page(call, CommentAudience.Filter(@object, CoreHub.CommentManager.GetComments(@object.Id))
                .Where(x => x.State is CommentState.Active or CommentState.Edited)
                .OrderBy(x => x.Created)
                .ToList(), x => new
                {
                    id = x.Id,
                    replyTo = x.ParentCommentId,
                    author = McpContent.Name(x.AuthorId),
                    created = McpContent.Moment(x.Created),
                    @internal = x.Visibility == CommentVisibility.InternalTeam,
                    text = McpContent.Plain(x.Content)
                });
        }
    }

    /// <summary>
    /// Lists the attachments of an object.
    /// </summary>
    public sealed class ListAttachmentsTool() : McpTool
    (
        "list_attachments",
        "List attachments",
        "Lists the files attached to an object, every version. Read one with get_attachment.",
        McpScopes.ReadContent,
        McpEffect.Read,
        McpContent.ObjectParameter,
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
            var @object = McpContent.Object(call.Text("object"));

            return McpContent.Page(call, CoreHub.AttachmentManager.GetAttachments(@object.Id)
                .Where(x => x.State == AttachmentState.Active)
                .OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Version)
                .ToList(), x => new
                {
                    id = x.Id,
                    fileName = x.FileName,
                    version = x.Version,
                    contentType = x.ContentType,
                    size = x.Size,
                    description = x.Description,
                    uploader = McpContent.Name(x.UploaderId),
                    created = McpContent.Moment(x.Created)
                });
        }
    }

    /// <summary>
    /// Reads the content of an attachment.
    /// </summary>
    public sealed class GetAttachmentTool() : McpTool
    (
        "get_attachment",
        "Read attachment",
        "Reads one attachment: text files as text, anything else in Base64.",
        McpScopes.ReadContent,
        McpEffect.Read,
        new McpParameter("attachment", McpType.String, "The id from list_attachments.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var attachment = Guid.TryParse(call.Text("attachment"), out var id) ? CoreHub.AttachmentManager.GetAttachment(id) : null;

            // an attachment is as visible as the object it hangs on
            if (attachment is not { State: AttachmentState.Active } || CoreHub.ObjectManager.GetObject(attachment.ObjectId) is not { } @object)
            {
                throw new McpToolException("There is no such attachment.");
            }

            if (attachment.Content is not { } content)
            {
                throw new McpToolException("The content of the attachment is not available.");
            }

            if (content.LongLength > McpHub.Settings.MaxAttachmentKilobytes * 1024L)
            {
                throw new McpToolException($"The attachment is larger than the {McpHub.Settings.MaxAttachmentKilobytes} KB this server returns.");
            }

            var type = attachment.ContentType?.Split(';')[0].Trim().ToLowerInvariant() ?? string.Empty;
            var text = type.StartsWith("text/", StringComparison.Ordinal) || type is "application/json" or "application/xml";

            return new
            {
                @object = @object.Key,
                fileName = attachment.FileName,
                version = attachment.Version,
                contentType = attachment.ContentType,
                text = text ? System.Text.Encoding.UTF8.GetString(content) : null,
                base64 = text ? null : Convert.ToBase64String(content)
            };
        }
    }

    /// <summary>
    /// Lists the relations of an object.
    /// </summary>
    public sealed class ListRelationsTool() : McpTool
    (
        "list_relations",
        "List relations",
        "Lists the relations of an object. The source blocks, contains or causes the target. Relations to objects the caller may not read are left out.",
        McpScopes.ReadContent,
        McpEffect.Read,
        McpContent.ObjectParameter,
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
            var @object = McpContent.Object(call.Text("object"));

            return McpContent.Page(call, CoreHub.ObjectRelationManager.GetRelations(@object.Id)
                .Select(x => (Relation: x, Source: CoreHub.ObjectManager.GetObject(x.SourceObjectId), Target: x.TargetObjectId is { } id ? CoreHub.ObjectManager.GetObject(id) : null))
                .Where(x => x.Source is not null && (x.Target is not null || x.Relation.TargetObjectId is null))
                .ToList(), x => new
                {
                    id = x.Relation.Id,
                    type = x.Relation.TypeKey,
                    label = McpContent.Translate(call, CoreHub.ObjectRelationTypeManager.GetRelationType(x.Relation.TypeKey)?.Label),
                    source = new { key = x.Source.Key, summary = x.Source.Summary },
                    target = x.Target is null ? (object)new { uri = x.Relation.TargetUri, title = x.Relation.TargetTitle } : new { key = x.Target.Key, summary = x.Target.Summary },
                    comment = x.Relation.Comment
                });
        }
    }

    /// <summary>
    /// Reads the commit history of an object.
    /// </summary>
    public sealed class GetHistoryTool() : McpTool
    (
        "get_history",
        "Read history",
        "Reads the changes of an object, newest first: who changed which field from what to what, and whether it happened through MCP.",
        McpScopes.ReadContent,
        McpEffect.Read,
        McpContent.ObjectParameter,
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
            var @object = McpContent.Object(call.Text("object"));

            McpContent.Demand(!ContentVisibility.ClassesWithoutHistory().Contains(@object.ClassId));

            var fields = ClassFields.All(@object.ClassId).ToDictionary(x => x.Id);

            string Show(Change change, string value) => change.FieldId is null && ObjectProperty.IsSystem(change.Name)
                ? string.Equals(change.Name, ObjectProperty.Description, StringComparison.OrdinalIgnoreCase) ? McpContent.Plain(value) : ObjectProperty.Describe(change.Name, value)
                : McpContent.Value(change.FieldId is { } id ? fields.GetValueOrDefault(id) : null, value);

            return McpContent.Page(call, CoreHub.CommitManager.GetHistory(@object.Id).OrderByDescending(x => x.Number).ToList(), x => new
            {
                version = x.Number,
                type = x.Type,
                author = x.CreatedBy?.Name ?? x.CreatedByName,
                created = McpContent.Moment(x.Created),
                viaMcp = x.Origin == AuditOrigin.Mcp,
                message = x.Message,
                changes = (x.Changes ?? []).OrderBy(c => c.Ordinal).Select(c => new { name = c.Name, from = Show(c, c.OldValue), to = Show(c, c.NewValue) }).ToList()
            });
        }
    }

    /// <summary>
    /// Lists the saved searches of the caller.
    /// </summary>
    public sealed class ListSavedSearchesTool() : McpTool
    (
        "list_saved_searches",
        "List saved searches",
        "Lists the caller's saved searches and those shared with them. Run one by passing its id to search_objects.",
        McpScopes.ReadContent,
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
            return McpContent.Page(call, CoreHub.SavedSearchManager.GetForOwner(call.IdentityId)
                .Concat(CoreHub.SavedSearchManager.GetSharedWith(call.IdentityId))
                .DistinctBy(x => x.Id)
                .Where(x => x.State == SavedSearchState.Active)
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(), x => new { id = x.Id, name = x.Name, description = McpContent.Plain(x.Description), wql = x.Query, own = x.OwnerId == call.IdentityId });
        }
    }

    /// <summary>
    /// Lists approvals.
    /// </summary>
    public sealed class ListApprovalsTool() : McpTool
    (
        "list_approvals",
        "List approvals",
        "Lists the approvals of an object, or without an object those waiting for a decision of the caller.",
        McpScopes.ReadContent,
        McpEffect.Read,
        new McpParameter("object", McpType.String, "The key of an object."),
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
            var approvals = call.Text("object") is { Length: > 0 } key
                ? CoreHub.ApprovalManager.GetApprovals(McpContent.Object(key).Id)
                : [.. CoreHub.ApprovalManager.GetObjectIds(ApprovalCondition.Awaiting)
                    .Where(x => CoreHub.ObjectManager.GetObject(x) is not null)
                    .SelectMany(CoreHub.ApprovalManager.GetApprovals)
                    .Where(x => x.State == ApprovalState.Pending && CoreHub.ApprovalManager.IsApprover(x, call.IdentityId))];

            return McpContent.Page(call, approvals.OrderByDescending(x => x.Requested).ToList(), Describe);
        }

        /// <summary>
        /// Writes an approval.
        /// </summary>
        /// <param name="approval">The approval.</param>
        /// <returns>The entry.</returns>
        internal static object Describe(Approval approval)
        {
            var steps = CoreHub.ApprovalManager.StepsOf(approval);

            return new
            {
                id = approval.Id,
                @object = CoreHub.ObjectManager.GetObject(approval.ObjectId)?.Key,
                policy = approval.PolicyName,
                state = approval.State,
                step = approval.State == ApprovalState.Pending ? steps.ElementAtOrDefault(approval.CurrentStep)?.Name : null,
                steps = steps.Select(x => x.Name).ToList(),
                requestedBy = McpContent.Name(approval.RequestedById),
                requested = McpContent.Moment(approval.Requested),
                note = approval.Note,
                decisions = (approval.Decisions ?? []).OrderBy(x => x.Decided)
                    .Select(x => new { by = McpContent.Name(x.IdentityId), verdict = x.Verdict, reason = x.Reason, decided = McpContent.Moment(x.Decided) }).ToList()
            };
        }
    }
}
