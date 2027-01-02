using KleeneStar.Core;
using KleeneStar.Core.WebApproval;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebPermission;
using KleeneStar.Core.WebPermissions;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using WebExpress.WebCore.Internationalization;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Mcp.WebTool
{
    /// <summary>
    /// Creates an object.
    /// </summary>
    public sealed class CreateObjectTool() : McpTool
    (
        "create_object",
        "Create object",
        "Creates an object of a class. Read the class with get_class first; required fields have to be given. An appointment or a poll has a tool of its own.",
        McpScopes.WriteContent,
        McpEffect.Write,
        new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
        new McpParameter("class", McpType.String, "The name of the class.", true),
        new McpParameter("summary", McpType.String, "The summary.", true),
        new McpParameter("description", McpType.String, "The description, as plain text."),
        new McpParameter("parent", McpType.String, "The key of the parent object."),
        new McpParameter("assignee", McpType.String, "The name of an account."),
        new McpParameter("securityLevel", McpType.String, "The name of a security level."),
        new McpParameter("fields", McpType.Map, "Field values by field name, as get_class describes them. An empty text clears a field. References take object keys, several separated by semicolons.")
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

            McpContent.Demand(ContentAuthorization.MayCreateIn(@class.Id, call.Request));

            // an object of another plugin's kind needs more than the core knows, a date or options
            if (@class.Kind is not (ObjectKind.Document or ObjectKind.Blog or ObjectKind.Issue or ObjectKind.Asset))
            {
                throw new McpToolException(McpHub.ToolManager.GetTool(CreateKindTool.NameOf(@class.Kind)) is { } tool
                    ? $"Objects of the kind '{@class.Kind}' are created by {tool.Name}."
                    : $"Objects of the kind '{@class.Kind}' cannot be created this way.");
            }

            if (call.Text("description") is { Length: > 0 } && string.Equals(@class.Renderer, "spreadsheet", StringComparison.OrdinalIgnoreCase))
            {
                throw new McpToolException("The description of this class is a spreadsheet and cannot be written as text.");
            }

            var parent = call.Text("parent") is { Length: > 0 } key ? McpContent.Object(key) : null;
            var created = McpContent.Attempt(() => ObjectWriter.Create(@class, parent, UpdateObjectTool.Read(call), call.IdentityId));

            return new { key = created.Key, version = CoreHub.CommitManager.GetHeadNumber(created.Id) };
        }
    }

    /// <summary>
    /// Changes an object.
    /// </summary>
    public sealed class UpdateObjectTool() : McpTool
    (
        "update_object",
        "Change object",
        "Changes the summary, description, assignee, security level or fields of one object. Only what is given changes; an empty text clears. A status changes through transition_object.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        McpContent.VersionParameter,
        new McpParameter("summary", McpType.String, "The new summary."),
        new McpParameter("description", McpType.String, "The new description as plain text. It replaces the whole description including its formatting."),
        new McpParameter("assignee", McpType.String, "The name of an account, or empty for nobody."),
        new McpParameter("securityLevel", McpType.String, "The name of a security level, or empty for none."),
        new McpParameter("fields", McpType.Map, "Field values by field name, as get_class describes them. An empty text clears a field. References take object keys, several separated by semicolons.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call);

            if (call.Text("description") is not null && WorkbookText.IsWorkbook(@object.Description))
            {
                throw new McpToolException("The description of this object is a spreadsheet and cannot be written as text.");
            }

            var changed = McpContent.Attempt(() => ObjectWriter.Update(@object, Read(call), call.Number("version", 0), call.IdentityId));

            return new { key = @object.Key, version = CoreHub.CommitManager.GetHeadNumber(@object.Id), changed };
        }

        /// <summary>
        /// Reads what a call wants written.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The change.</returns>
        internal static ObjectWrite Read(McpCall call)
        {
            return new ObjectWrite
            {
                Summary = call.Text("summary"),
                Description = call.Text("description"),
                Assignee = call.Text("assignee"),
                SecurityLevel = call.Text("securityLevel"),
                Values = call.Map("fields")
            };
        }
    }

    /// <summary>
    /// Moves an object in the hierarchy.
    /// </summary>
    public sealed class MoveObjectTool() : McpTool
    (
        "move_object",
        "Move object",
        "Moves an object under another parent of its workspace, or to the top level.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        McpContent.VersionParameter,
        new McpParameter("parent", McpType.String, "The key of the new parent, or empty for the top level.", true)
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
            var parent = call.Text("parent") is { Length: > 0 } key ? McpContent.Object(key) : null;

            McpContent.Demand(ContentAuthorization.MayMove(@object, parent, call.Request));

            var head = CoreHub.CommitManager.GetHeadNumber(@object.Id);

            if (head != call.Number("version", 0))
            {
                throw new ObjectVersionConflictException(@object.Id, call.Number("version", 0), head);
            }

            // the parent seen here is compared once more under the lock of the hierarchy
            McpContent.Attempt(() => CoreHub.ObjectManager.SetParent(@object.Id, parent?.Id, @object.ParentId));

            return new { key = @object.Key, version = CoreHub.CommitManager.GetHeadNumber(@object.Id), parent = parent?.Key };
        }
    }

    /// <summary>
    /// Executes a workflow transition.
    /// </summary>
    public sealed class TransitionObjectTool() : McpTool
    (
        "transition_object",
        "Change status",
        "Moves an object to another status of its workflow. get_object lists the statuses on offer. Guards and validators apply.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        McpContent.VersionParameter,
        new McpParameter("status", McpType.String, "The name of the target status.", true),
        new McpParameter("field", McpType.String, "The workflow field, when the object has several."),
        new McpParameter("fields", McpType.Map, "Field values by field name, as get_class describes them. An empty text clears a field. References take object keys, several separated by semicolons.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call, typeof(TransitionExecutePermission));
            var values = call.Map("fields");
            var expected = call.Number("version", 0);
            var head = CoreHub.CommitManager.GetHeadNumber(@object.Id);

            McpContent.Demand(values.Count == 0 || ContentAuthorization.MayWrite(@object, call.Request));

            if (head != expected)
            {
                throw new ObjectVersionConflictException(@object.Id, expected, head);
            }

            var offered = Offered(@object, call.IdentityId).ToList();
            var matches = offered
                .Where(x => string.Equals(x.Target.Name, call.Text("status")?.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(x => call.Text("field") is not { Length: > 0 } name || string.Equals(x.Field.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count != 1)
            {
                throw new McpToolException(matches.Count > 1
                    ? "Several workflow fields offer this status; name one in 'field'."
                    : $"The status '{call.Text("status")}' is not on offer. Possible: {string.Join(", ", offered.Select(x => x.Target.Name).Distinct())}.");
            }

            var write = new ObjectWrite { Values = values };

            // the values are written with the commit of the move, so a unique one is kept still
            // until that is written and not only while the writer runs
            using var held = values.Count > 0 ? ObjectWriteRules.HoldUnique(@object.ClassId) : null;

            // refused before anything happens when a value does not fit
            ObjectWriter.Preview(@object, write, call.IdentityId);

            using (var scope = CoreHub.CommitManager.BeginCommit(@object.Id, CommitType.Transitioned, call.IdentityId))
            {
                scope.ExpectedNumber = expected;

                try
                {
                    var result = CoreHub.WorkflowManager.ExecuteTransition(@object.Id, matches[0].Field.Id, matches[0].Target.Id, call.IdentityId, values);

                    if (!result.Succeeded)
                    {
                        var reasons = (result.ValidationErrors ?? []).Select(x => I18N.Translate(call.Request, x)).ToArray();

                        throw new McpToolException((I18N.Translate(call.Request, result.Message, string.Join(", ", reasons)) + " " + string.Join(" ", reasons)).Trim());
                    }

                    if (values.Count > 0)
                    {
                        ObjectWriter.Update(@object, write, expected, call.IdentityId);
                    }
                }
                catch
                {
                    scope.Abort();

                    throw;
                }
            }

            return new { key = @object.Key, status = matches[0].Target.Name, version = CoreHub.CommitManager.GetHeadNumber(@object.Id) };
        }

        /// <summary>
        /// Returns the statuses an identity may move an object to.
        /// </summary>
        /// <param name="object">The object.</param>
        /// <param name="identityId">The identity.</param>
        /// <returns>The workflow fields with the statuses on offer.</returns>
        internal static IEnumerable<(Field Field, Status Target)> Offered(ObjectEntity @object, Guid identityId)
        {
            foreach (var field in ClassFields.Active(@object.ClassId).Where(x => x is { FieldType: FieldType.Workflow, WorkflowId: not null }))
            {
                if (CoreHub.WorkflowManager.GetWorkflowWithStructure(field.WorkflowId.Value) is not { } workflow)
                {
                    continue;
                }

                var current = CoreHub.WorkflowManager.ResolveStatus(workflow, CoreHub.ValueManager.GetValue(@object.Id, field.Id)?.Data);

                foreach (var target in CoreHub.WorkflowManager.GetOfferedStatuses(workflow, current, @object, field, identityId))
                {
                    yield return (field, target);
                }
            }
        }
    }

    /// <summary>
    /// Writes a comment.
    /// </summary>
    public sealed class AddCommentTool() : McpTool
    (
        "add_comment",
        "Add comment",
        "Writes a comment on an object, or a reply to one, in the name of the caller.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        new McpParameter("text", McpType.String, "The comment, as plain text.", true),
        new McpParameter("internal", McpType.Boolean, "True for a note only the service team reads."),
        new McpParameter("replyTo", McpType.String, "The id of the comment to answer. A reply has the audience of that comment.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call, typeof(ObjectCommentPermission));
            var text = call.Text("text")?.Trim();

            if (string.IsNullOrEmpty(text))
            {
                throw new McpToolException("The comment is empty.");
            }

            if (CoreHub.WorkspaceManager.IsHome(@object))
            {
                throw new McpToolException("The home page of a workspace takes no comments.");
            }

            Comment parent = null;

            if (call.Text("replyTo") is { Length: > 0 } replyTo)
            {
                parent = Guid.TryParse(replyTo, out var id) ? CoreHub.CommentManager.GetComment(id) : null;

                if (parent is null || parent.ObjectId != @object.Id || !CommentAudience.Reaches(parent) || parent.State is CommentState.Deleted or CommentState.Hidden)
                {
                    throw new McpToolException("There is no such comment to answer.");
                }

                // the thread has one level: a reply to a reply joins it
                parent = parent.ParentCommentId is { } rootId ? CoreHub.CommentManager.GetComment(rootId) ?? parent : parent;
            }

            // a reply never widens the audience of what it answers
            var visibility = parent?.Visibility ?? (call.Flag("internal") ? CommentVisibility.InternalTeam : CommentVisibility.Public);

            McpContent.Demand(visibility != CommentVisibility.InternalTeam || CommentAudience.MayWriteInternal(@object));

            if (parent is not null && call.Flag("internal") && visibility != CommentVisibility.InternalTeam)
            {
                throw new McpToolException("A reply has the audience of the comment it answers, and that one is public.");
            }

            var comment = new Comment
            {
                Id = Guid.NewGuid(),
                ObjectId = @object.Id,
                AuthorId = call.IdentityId,
                Content = text,
                State = CommentState.Active,
                Visibility = visibility,
                ParentCommentId = parent?.Id,
                Created = DateTime.UtcNow,
                Updated = DateTime.UtcNow
            };

            CoreHub.CommentManager.Add(comment);

            return new { id = comment.Id, @object = @object.Key };
        }
    }

    /// <summary>
    /// Adds tags.
    /// </summary>
    public sealed class AddTagsTool() : McpTool
    (
        "add_tags",
        "Add tags",
        "Adds tags to an object. Tags it has already stay as they are.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        new McpParameter("tags", McpType.Strings, "The tags.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call);

            foreach (var tag in call.List("tags"))
            {
                CoreHub.ObjectTagManager.Add(@object.Id, tag, null);
            }

            return new { key = @object.Key, tags = CoreHub.ObjectTagManager.GetTags(@object.Id).Select(x => x.Name).ToList() };
        }
    }

    /// <summary>
    /// Removes tags.
    /// </summary>
    public sealed class RemoveTagsTool() : McpTool
    (
        "remove_tags",
        "Remove tags",
        "Removes tags from an object.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        new McpParameter("tags", McpType.Strings, "The tags.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call);
            var names = call.List("tags").Select(ObjectTag.Normalize).ToHashSet();

            foreach (var tag in CoreHub.ObjectTagManager.GetTags(@object.Id).Where(x => names.Contains(x.Name)).ToList())
            {
                CoreHub.ObjectTagManager.Remove(tag.Id);
            }

            return new { key = @object.Key, tags = CoreHub.ObjectTagManager.GetTags(@object.Id).Select(x => x.Name).ToList() };
        }
    }

    /// <summary>
    /// Relates two objects.
    /// </summary>
    public sealed class AddRelationTool() : McpTool
    (
        "add_relation",
        "Add relation",
        "Relates two objects by a type from list_relation_types. The source blocks or contains the target.",
        McpScopes.WriteContent,
        McpEffect.Write,
        new McpParameter("source", McpType.String, "The key of the source object.", true),
        new McpParameter("target", McpType.String, "The key of the target object.", true),
        new McpParameter("type", McpType.String, "The key of the relation type.", true),
        new McpParameter("comment", McpType.String, "A remark.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var source = McpContent.Object(call.Text("source"));
            var target = McpContent.Object(call.Text("target"));

            McpContent.Demand(ContentAuthorization.MayWrite(source, call.Request, typeof(ObjectRelationPermission)));

            var relation = McpContent.Attempt(() => ObjectRelationWriter.Add(source, target, call.Text("type"), call.Text("comment"), call.IdentityId));

            return new { id = relation.Id, source = source.Key, target = target.Key, type = relation.TypeKey };
        }
    }

    /// <summary>
    /// Attaches a file.
    /// </summary>
    public sealed class AddAttachmentTool() : McpTool
    (
        "add_attachment",
        "Add attachment",
        "Attaches a file to an object. A file of the same name becomes a new version; nothing is overwritten.",
        McpScopes.WriteContent,
        McpEffect.Write,
        McpContent.ObjectParameter,
        new McpParameter("fileName", McpType.String, "The name of the file with its extension.", true),
        new McpParameter("base64", McpType.String, "The content in Base64.", true),
        new McpParameter("contentType", McpType.String, "The media type, for example text/plain."),
        new McpParameter("description", McpType.String, "A description.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @object = McpContent.Writable(call, typeof(ObjectAttachPermission));
            var name = Path.GetFileName(call.Text("fileName")?.Replace('\\', '/').Trim());
            var content = new byte[Math.Max(1, (call.Text("base64")?.Length ?? 0) * 3 / 4 + 3)];

            if (string.IsNullOrEmpty(name) || !Convert.TryFromBase64String(call.Text("base64") ?? string.Empty, content, out var length) || length == 0)
            {
                throw new McpToolException("A file name and a content in Base64 are needed.");
            }

            if (length > McpHub.Settings.MaxAttachmentKilobytes * 1024L)
            {
                throw new McpToolException($"The file is larger than the {McpHub.Settings.MaxAttachmentKilobytes} KB this server takes.");
            }

            var type = MediaTypeHeaderValue.TryParse(call.Text("contentType"), out var parsed) ? parsed.MediaType : "application/octet-stream";
            var attachment = CoreHub.AttachmentManager.Add(@object.Id, name, type, content[..length], call.Text("description"), call.IdentityId)
                ?? throw new McpToolException("The file could not be attached.");

            return new { id = attachment.Id, @object = @object.Key, fileName = attachment.FileName, version = attachment.Version };
        }
    }
}
