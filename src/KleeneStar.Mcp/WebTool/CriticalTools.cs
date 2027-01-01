using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebPermission;
using KleeneStar.Core.WebPermissions;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using WebExpress.WebCore.Internationalization;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Mcp.WebTool
{
    /// <summary>
    /// Deletes an object for good.
    /// </summary>
    public sealed class DeleteObjectTool() : McpTool
    (
        "delete_object",
        "Delete object",
        "Deletes an object for good, with its comments, attachments and relations.",
        McpScopes.WriteContent,
        McpEffect.Critical,
        McpContent.ObjectParameter,
        new McpParameter("recursive", McpType.Boolean, "True to delete everything beneath it as well. Without it an object with children is refused.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var versions = call.Basis<IReadOnlyDictionary<Guid, int>>();
            var plan = Plan(call);

            if (versions.Count == 1 && versions.TryGetValue(plan.Root.Id, out var version))
            {
                McpContent.Attempt(() => CoreHub.ObjectManager.Remove(plan.Root.Id, version));
            }
            else
            {
                var operation = McpContent.Attempt(() => CoreHub.ObjectOperationManager.DeleteConfirmed(plan.Root.Id, versions, call.IdentityId, x => ContentAuthorization.MayWrite(x, call.Request))).Operation;

                if (operation is not { State: ObjectOperationState.Completed })
                {
                    throw new McpToolException($"The deletion stopped after {operation?.Done ?? 0} of {versions.Count} objects. {operation?.Error}".TrimEnd());
                }
            }

            return new { deleted = plan.Items.Select(x => x.Key).ToList() };
        }

        /// <summary>
        /// Works out what the call would do.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview.</returns>
        public override McpPreview Preview(McpCall call)
        {
            var plan = Plan(call);
            var versions = McpContent.Versions(plan.Items);

            return new McpPreview
            (
                new
                {
                    action = "Delete for good; this cannot be undone.",
                    count = plan.Items.Count,
                    objects = plan.Items.Select(x => new
                    {
                        key = x.Key,
                        summary = x.Summary,
                        comments = CoreHub.CommentManager.GetComments(x.Id).Count(c => c.State != CommentState.Deleted && CommentAudience.Reaches(c)),
                        attachments = CoreHub.AttachmentManager.GetAttachments(x.Id).Count()
                    }).ToList()
                },
                McpContent.State(versions) + "|" + string.Join(";", plan.Items.SelectMany(x => CoreHub.CommentManager.GetComments(x.Id).Select(c => c.Id).Concat(CoreHub.AttachmentManager.GetAttachments(x.Id).Select(a => a.Id))).Order()),
                versions
            );
        }

        /// <summary>
        /// Works out which objects go.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The plan, with at least the object itself.</returns>
        private static ObjectOperationPlan Plan(McpCall call)
        {
            var @object = McpContent.Writable(call);

            if (CoreHub.WorkspaceManager.IsHome(@object))
            {
                throw new McpToolException("The home page of a workspace cannot be deleted.");
            }

            var plan = CoreHub.ObjectOperationManager.Plan(ObjectOperationKinds.Delete, @object.Id, null, x => ContentAuthorization.MayWrite(x, call.Request));

            if (plan.Refused)
            {
                throw new McpToolException(string.Format(CultureInfo.InvariantCulture, I18N.Translate(call.Request, plan.RefusalKey), plan.RefusalArguments ?? []));
            }

            if (plan.Items.Count > 1 && !call.Flag("recursive"))
            {
                throw new McpToolException($"There are {plan.Items.Count - 1} objects beneath it. Set 'recursive' to delete them as well.");
            }

            // a tree beyond the limit of the request would be deleted in the background, where the
            // change could no longer be told as one made through MCP
            var limit = Math.Max(1, Math.Min(McpHub.Settings.MaxBulk, (CoreHub.HierarchySettings ?? new HierarchySettings()).InlineLimit));

            return plan.Items.Count <= limit
                ? plan
                : throw new McpToolException($"The deletion would reach {plan.Items.Count} objects; at most {limit} are allowed in one call.");
        }
    }

    /// <summary>
    /// Changes many objects the same way.
    /// </summary>
    public sealed class BulkUpdateObjectsTool() : McpTool
    (
        "bulk_update_objects",
        "Change many objects",
        "Sets the same assignee, security level or fields on several objects, or adds tags to them.",
        McpScopes.WriteContent,
        McpEffect.Critical,
        new McpParameter("objects", McpType.Strings, "The keys of the objects.", true),
        new McpParameter("assignee", McpType.String, "The name of an account, or empty for nobody."),
        new McpParameter("securityLevel", McpType.String, "The name of a security level, or empty for none."),
        new McpParameter("fields", McpType.Map, "Field values by field name, as get_class describes them. An empty text clears a field. References take object keys, several separated by semicolons."),
        new McpParameter("addTags", McpType.Strings, "Tags to add.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var versions = call.Basis<IReadOnlyDictionary<Guid, int>>();
            var updated = new List<object>();
            var failed = new List<object>();

            foreach (var @object in Targets(call))
            {
                try
                {
                    // the version that was confirmed, not the one the object has by now
                    var version = versions.TryGetValue(@object.Id, out var confirmed) ? confirmed : throw new McpToolException("The object was not confirmed.");
                    var changed = McpContent.Attempt(() => ObjectWriter.Update(@object, UpdateObjectTool.Read(call), version, call.IdentityId));

                    foreach (var tag in call.List("addTags"))
                    {
                        CoreHub.ObjectTagManager.Add(@object.Id, tag, null);
                    }

                    updated.Add(new { key = @object.Key, version = CoreHub.CommitManager.GetHeadNumber(@object.Id), changed });
                }
                catch (Exception ex) when (ex is McpToolException or ObjectWriteException or ObjectVersionConflictException)
                {
                    failed.Add(new { key = @object.Key, reason = ex.Message });
                }
            }

            return new { updated, failed };
        }

        /// <summary>
        /// Works out what the call would do.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview.</returns>
        public override McpPreview Preview(McpCall call)
        {
            var write = UpdateObjectTool.Read(call);
            var targets = Targets(call);
            var versions = McpContent.Versions(targets);
            var tags = call.List("addTags");

            return new McpPreview
            (
                new
                {
                    action = "Change several objects.",
                    count = targets.Count,
                    objects = targets.Select(x => new { key = x.Key, summary = x.Summary, changes = ObjectWriter.Preview(x, write, call.IdentityId) }).ToList(),
                    assignee = write.Assignee,
                    securityLevel = write.SecurityLevel,
                    fields = write.Values,
                    addTags = tags
                },
                McpContent.State(versions),
                versions
            );
        }

        /// <summary>
        /// Returns the objects a call names.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The objects, all of them writable.</returns>
        private static List<ObjectEntity> Targets(McpCall call)
        {
            var keys = call.List("objects");

            if (keys.Count == 0 || keys.Count > McpHub.Settings.MaxBulk)
            {
                throw new McpToolException($"Name between 1 and {McpHub.Settings.MaxBulk} objects.");
            }

            var objects = keys.Select(McpContent.Object).DistinctBy(x => x.Id).ToList();
            var refused = objects.Where(x => !ContentAuthorization.MayWrite(x, call.Request)).Select(x => x.Key).ToList();

            return refused.Count == 0 ? objects : throw new McpToolException($"You may not change: {string.Join(", ", refused)}.");
        }
    }

    /// <summary>
    /// Decides an approval.
    /// </summary>
    public sealed class DecideApprovalTool() : McpTool
    (
        "decide_approval",
        "Decide approval",
        "Approves or rejects an approval that waits for the caller. The decision counts as theirs and may move the object on.",
        McpScopes.WriteContent,
        McpEffect.Critical,
        new McpParameter("approval", McpType.String, "The id from list_approvals.", true),
        new McpParameter("verdict", McpType.String, "The decision.", true, ["approve", "reject"]),
        new McpParameter("reason", McpType.String, "The reason. A rejection needs one.")
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var basis = call.Basis<DecisionBasis>();
            var approval = Resolve(call);
            var decided = CoreHub.ApprovalManager.Decide(approval.Id, call.IdentityId, call.Text("verdict") == "approve" ? ApprovalVerdict.Approve : ApprovalVerdict.Reject, call.Text("reason"), basis.ApprovalVersion, basis.ObjectVersion);

            return ListApprovalsTool.Describe(decided);
        }

        /// <summary>
        /// Works out what the call would do.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview.</returns>
        public override McpPreview Preview(McpCall call)
        {
            var approval = Resolve(call);
            var @object = CoreHub.ObjectManager.GetObject(approval.ObjectId);
            var versions = McpContent.Versions([@object]);

            return new McpPreview
            (
                new
                {
                    action = call.Text("verdict") == "approve" ? "Approve in your name." : "Reject in your name.",
                    reason = call.Text("reason"),
                    summary = @object.Summary,
                    approval = ListApprovalsTool.Describe(approval)
                },
                $"{approval.Version:N}:{approval.CurrentStep}:{approval.State}|" + McpContent.State(versions),
                new DecisionBasis(approval.Version, versions[@object.Id])
            );
        }

        /// <summary>
        /// Returns the approval a call names, when it waits for the caller.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The approval.</returns>
        private static Approval Resolve(McpCall call)
        {
            var approval = Guid.TryParse(call.Text("approval"), out var id) ? CoreHub.ApprovalManager.GetApproval(id) : null;

            if (approval is null || CoreHub.ObjectManager.GetObject(approval.ObjectId) is null)
            {
                throw new McpToolException("There is no such approval.");
            }

            return approval.State == ApprovalState.Pending && CoreHub.ApprovalManager.IsApprover(approval, call.IdentityId)
                ? approval
                : throw new McpToolException("This approval does not wait for a decision of yours.");
        }

        /// <summary>
        /// What a decision is confirmed for.
        /// </summary>
        /// <param name="ApprovalVersion">The version of the approval.</param>
        /// <param name="ObjectVersion">The version of the object.</param>
        private sealed record DecisionBasis(Guid ApprovalVersion, int ObjectVersion);
    }

    /// <summary>
    /// Deletes a comment.
    /// </summary>
    public sealed class DeleteCommentTool() : McpTool
    (
        "delete_comment",
        "Delete comment",
        "Deletes the text of a comment.",
        McpScopes.WriteContent,
        McpEffect.Critical,
        new McpParameter("comment", McpType.String, "The id from list_comments.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var comment = Resolve(call);

            McpContent.Attempt(() => CoreHub.CommentManager.SoftDelete(comment.Id, call.Basis<DateTime>()));

            return new { deleted = comment.Id };
        }

        /// <summary>
        /// Works out what the call would do.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview.</returns>
        public override McpPreview Preview(McpCall call)
        {
            var comment = Resolve(call);

            return new McpPreview
            (
                new
                {
                    action = "Delete a comment; its text is lost.",
                    @object = CoreHub.ObjectManager.GetObject(comment.ObjectId)?.Key,
                    author = McpContent.Name(comment.AuthorId),
                    created = McpContent.Moment(comment.Created),
                    text = McpContent.Plain(comment.Content)
                },
                $"{comment.Id:N}:{comment.Updated.Ticks}",
                comment.Updated
            );
        }

        /// <summary>
        /// Returns the comment a call names, when the caller may change it.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The comment.</returns>
        private static Comment Resolve(McpCall call)
        {
            var comment = Guid.TryParse(call.Text("comment"), out var id) ? CoreHub.CommentManager.GetComment(id) : null;

            if (comment is null || comment.State == CommentState.Deleted || !CommentAudience.Reaches(comment) || CoreHub.ObjectManager.GetObject(comment.ObjectId) is not { } @object)
            {
                throw new McpToolException("There is no such comment.");
            }

            McpContent.Demand(comment.AuthorId == CoreHub.SessionManager.GetCurrentIdentityId(call.Request)
                && ContentAuthorization.MayWrite(@object, call.Request, typeof(ObjectCommentPermission)));

            return comment;
        }
    }

    /// <summary>
    /// Removes a relation.
    /// </summary>
    public sealed class RemoveRelationTool() : McpTool
    (
        "remove_relation",
        "Remove relation",
        "Removes a relation between two objects.",
        McpScopes.WriteContent,
        McpEffect.Critical,
        new McpParameter("relation", McpType.String, "The id from list_relations.", true)
    )
    {
        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var relation = Resolve(call, out _, out _);

            McpContent.Attempt(() => CoreHub.ObjectRelationManager.Remove(relation, call.Basis<DateTime>()));

            return new { removed = relation.Id };
        }

        /// <summary>
        /// Works out what the call would do.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The preview.</returns>
        public override McpPreview Preview(McpCall call)
        {
            var relation = Resolve(call, out var source, out var target);

            return new McpPreview
            (
                new { action = "Remove a relation.", type = relation.TypeKey, source = source.Key, target = target?.Key ?? relation.TargetUri, comment = relation.Comment },
                $"{relation.Id:N}:{relation.Updated.Ticks}",
                relation.Updated
            );
        }

        /// <summary>
        /// Returns the relation a call names, when the caller sees both ends and may change it.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="source">The source end.</param>
        /// <param name="target">The target end, or <see langword="null"/> for an address.</param>
        /// <returns>The relation.</returns>
        private static ObjectRelation Resolve(McpCall call, out ObjectEntity source, out ObjectEntity target)
        {
            var relation = Guid.TryParse(call.Text("relation"), out var id) ? CoreHub.ObjectRelationManager.GetRelation(id) : null;

            source = relation is null ? null : CoreHub.ObjectManager.GetObject(relation.SourceObjectId);
            target = relation?.TargetObjectId is { } targetId ? CoreHub.ObjectManager.GetObject(targetId) : null;

            if (source is null || (target is null && relation.TargetObjectId is not null))
            {
                throw new McpToolException("There is no such relation.");
            }

            McpContent.Demand(ContentAuthorization.MayWrite(source, call.Request, typeof(ObjectRelationPermission)));

            return relation;
        }
    }
}
