using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Mcp.Test.Fixture;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using System.Text.Json;

namespace KleeneStar.Mcp.Test.WebTool
{
    /// <summary>
    /// Tests of the tools: what they show, what they refuse, and the confirmation of critical
    /// calls.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestMcpTools
    {
        /// <summary>
        /// Returns the current version of an object.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The version.</returns>
        private static int Version(string key)
        {
            return McpHubFixture.Call("get_object", new { @object = key }).Result.GetProperty("version").GetInt32();
        }

        /// <summary>
        /// Previews a deletion.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The confirmation.</returns>
        private static string Confirmation(string key)
        {
            var (failed, text, result) = McpHubFixture.Call("delete_object", new { @object = key });

            Assert.False(failed, text);
            Assert.True(result.GetProperty("confirmationRequired").GetBoolean());

            return result.GetProperty("confirmation").GetString();
        }

        /// <summary>
        /// Every reading tool runs, and none lets a secret out.
        /// </summary>
        [Fact]
        public void Reading_LeaksNoSecret()
        {
            McpHubFixture.Initialize(nameof(Reading_LeaksNoSecret));

            // an administrator sees the most there is to see
            using (var db = InMemoryDbContextFactory.Create(nameof(Reading_LeaksNoSecret)))
            {
                db.Identities.First(x => x.Id == McpHubFixture.UserId).GroupMemberships.Add(new IdentityGroupMembership
                {
                    Group = new Group { Id = Group.AdministratorsId, Name = "Administrators", State = GroupState.Active }
                });
                db.SaveChanges();
            }

            var version = Version("DEV-1");

            McpHubFixture.Call("update_object", new { @object = "DEV-1", version, fields = new { Key = "another-secret" } });

            foreach (var tool in McpHub.ToolManager.Tools.Where(x => x.Effect == McpEffect.Read))
            {
                var arguments = tool.Parameters.Where(x => x.Required).ToDictionary(x => x.Name, x => x.Name switch
                {
                    "object" => "DEV-1",
                    "workspace" => "DEV",
                    "class" => "Ticket",
                    _ => Guid.NewGuid().ToString()
                });
                var (failed, text, _) = McpHubFixture.Call(tool.Name, arguments);

                Assert.True(!failed || tool.Name == "get_attachment", $"{tool.Name}: {text}");
                Assert.DoesNotContain("internal error", text);

                foreach (var secret in new[] { "top-secret-value", "another-secret", "$hash", "subject-of-erika" })
                {
                    Assert.DoesNotContain(secret, text);
                }
            }

            Assert.Contains("erika@example.com", McpHubFixture.Call("list_users").Text);
        }

        /// <summary>
        /// An editor document is read as plain text in a text field too, and a secret stays one
        /// whatever its value looks like.
        /// </summary>
        [Fact]
        public void Values_ArePlainText()
        {
            const string document = """{"version":1,"doc":{"type":"doc","children":[{"type":"p","attrs":{},"children":[{"type":"text","text":"Hello","marks":{}}]}]}}""";

            foreach (var type in new[] { FieldType.Text, FieldType.RichText })
            {
                Assert.Equal("Hello", Mcp.WebTool.McpContent.Value(new Field { FieldType = type }, document));
            }

            Assert.DoesNotContain("Hello", Mcp.WebTool.McpContent.Value(new Field { FieldType = FieldType.Password }, document));
            Assert.DoesNotContain("Hello", Mcp.WebTool.McpContent.Value(null, document));
        }

        /// <summary>
        /// An ordinary account sees names only and none of the administration.
        /// </summary>
        [Fact]
        public void Administration_IsForAdministrators()
        {
            McpHubFixture.Initialize(nameof(Administration_IsForAdministrators));

            var users = McpHubFixture.Call("list_users").Text;

            Assert.Contains("Max Power", users);
            Assert.DoesNotContain("max@example.com", users);
            Assert.True(McpHubFixture.Call("list_groups").Failed);
            Assert.True(McpHubFixture.Call("list_permissions", new { workspace = "DEV" }).Failed);
            Assert.True(McpHubFixture.Call("get_workflows", new { workspace = "DEV", @class = "Ticket" }).Failed);
            Assert.False(McpHubFixture.Call("get_class", new { workspace = "DEV", @class = "Ticket" }).Failed);
        }

        /// <summary>
        /// An object behind a security level the caller is not cleared for does not exist.
        /// </summary>
        [Fact]
        public void SecurityLevel_HidesObject()
        {
            McpHubFixture.Initialize(nameof(SecurityLevel_HidesObject));

            var search = McpHubFixture.Call("search_objects");

            Assert.Equal(2, search.Result.GetProperty("total").GetInt32());
            Assert.DoesNotContain("DEV-3", search.Text);

            var hidden = McpHubFixture.Call("get_object", new { @object = "DEV-3" });
            var missing = McpHubFixture.Call("get_object", new { @object = "DEV-9" });

            Assert.True(hidden.Failed);
            Assert.Equal(missing.Text.Replace("DEV-9", "DEV-3"), hidden.Text);

            foreach (var (tool, arguments) in new (string, object)[]
            {
                ("update_object", new { @object = "DEV-3", version = 0, summary = "x" }),
                ("delete_object", new { @object = "DEV-3" }),
                ("add_comment", new { @object = "DEV-3", text = "x" }),
                ("add_tags", new { @object = "DEV-3", tags = new[] { "x" } }),
                ("add_relation", new { source = "DEV-1", target = "DEV-3", type = "blocks" }),
                ("bulk_update_objects", new { objects = new[] { "DEV-1", "DEV-3" }, assignee = "Max Power" })
            })
            {
                Assert.True(McpHubFixture.Call(tool, arguments).Failed, tool);
            }

            Assert.True(McpHubFixture.Call("update_object", new { @object = "DEV-1", version = Version("DEV-1"), securityLevel = "Board" }).Failed);
        }

        /// <summary>
        /// WQL finds objects, and an invalid query is explained.
        /// </summary>
        [Fact]
        public void Search()
        {
            McpHubFixture.Initialize(nameof(Search));

            Assert.Equal(1, McpHubFixture.Call("search_objects", new { wql = "Summary ~ '2'" }).Result.GetProperty("total").GetInt32());
            Assert.Equal(1, McpHubFixture.Call("search_objects", new { text = "object 1", workspace = "DEV" }).Result.GetProperty("total").GetInt32());
            Assert.True(McpHubFixture.Call("search_objects", new { limit = 1 }).Result.GetProperty("more").GetBoolean());
            Assert.True(McpHubFixture.Call("search_objects", new { wql = "Summary ~~~" }).Failed);
        }

        /// <summary>
        /// A change names the version it is based on; it is attributed to the user and marked as
        /// made through MCP in history and audit log.
        /// </summary>
        [Fact]
        public void Update()
        {
            McpHubFixture.Initialize(nameof(Update));
            CoreHub.AuditManager.Connect();

            var version = Version("DEV-1");
            var (failed, text, result) = McpHubFixture.Call("update_object", new { @object = "DEV-1", version, summary = "Changed", assignee = "Max Power", fields = new { Cause = "cable" } });

            Assert.False(failed, text);
            Assert.True(result.GetProperty("version").GetInt32() > version);

            var stale = McpHubFixture.Call("update_object", new { @object = "DEV-1", version, summary = "Lost" });

            Assert.True(stale.Failed);
            Assert.Contains("changed by somebody else", stale.Text);
            Assert.Equal("Changed", McpHubFixture.Call("get_object", new { @object = "DEV-1" }).Result.GetProperty("summary").GetString());

            var commit = McpHubFixture.Call("get_history", new { @object = "DEV-1" }).Result.GetProperty("items")[0];

            Assert.True(commit.GetProperty("viaMcp").GetBoolean());
            Assert.Equal("Erika Mustermann", commit.GetProperty("author").GetString());

            var audited = CoreHub.AuditManager.GetEvents(new WebExpress.WebIndex.Queries.Query<AuditEvent>()).Where(x => x.Origin == AuditOrigin.Mcp).ToList();

            Assert.NotEmpty(audited);
            Assert.All(audited, x => Assert.Equal(McpHubFixture.UserId, x.ActorId));
        }

        /// <summary>
        /// A status changes along the workflow only.
        /// </summary>
        [Fact]
        public void Transition()
        {
            McpHubFixture.Initialize(nameof(Transition));

            var version = Version("DEV-1");

            Assert.True(McpHubFixture.Call("update_object", new { @object = "DEV-1", version, fields = new { Status = "Done" } }).Failed);
            Assert.True(McpHubFixture.Call("transition_object", new { @object = "DEV-1", version, status = "Nowhere" }).Failed);
            Assert.True(McpHubFixture.Call("transition_object", new { @object = "DEV-1", version = version + 1, status = "Done" }).Failed);

            var (failed, text, _) = McpHubFixture.Call("transition_object", new { @object = "DEV-1", version, status = "done", fields = new { Cause = "cable" } });

            Assert.False(failed, text);

            var fields = McpHubFixture.Call("get_object", new { @object = "DEV-1" }).Result.GetProperty("fields");

            Assert.Equal(("Done", "cable"), (fields.GetProperty("Status").GetString(), fields.GetProperty("Cause").GetString()));
        }

        /// <summary>
        /// A move that carries a unique value keeps it still until its commit is written, and a
        /// taken one refuses the move. What the post functions changed about the object stays
        /// when the values are written after them.
        /// </summary>
        [Fact]
        public void Transition_KeepsAUniqueValueUntilItIsWritten()
        {
            const string database = nameof(Transition_KeepsAUniqueValueUntilItIsWritten);

            McpHubFixture.Initialize(database);

            using (var db = InMemoryDbContextFactory.Create(database))
            {
                db.Fields.Single(x => x.Name == "Cause").Unique = true;
                db.Transitions.Single(x => x.Name == "Close").PostFunctionKeys = ["assign.to.actor"];
                db.Objects.Single(x => x.Key == "DEV-1").AssigneeId = null;
                db.SaveChanges();
            }

            var taken = McpHubFixture.Call("create_object", new { workspace = "DEV", @class = "Ticket", summary = "First", fields = new { Cause = "power" } });

            Assert.False(taken.Failed, taken.Text);

            var version = Version("DEV-1");
            var refused = McpHubFixture.Call("transition_object", new { @object = "DEV-1", version, status = "Done", fields = new { Cause = "power" } });

            Assert.True(refused.Failed);
            Assert.Contains("already used", refused.Text);
            Assert.Equal(version, Version("DEV-1"));

            using var entered = new ManualResetEventSlim();
            var waited = false;
            var classId = CoreHub.ObjectManager.GetObjectByKey("DEV-1").ClassId;

            void Closing(object sender, CommitClosingEventArgs e)
            {
                // somebody else who wants to write a unique value now has to wait
                new Thread(() => { using (ObjectWriteRules.HoldUnique(classId)) { entered.Set(); } }) { IsBackground = true }.Start();
                waited = !entered.Wait(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
            }

            CoreHub.CommitManager.CommitClosing += Closing;

            try
            {
                var moved = McpHubFixture.Call("transition_object", new { @object = "DEV-1", version, status = "Done", fields = new { Cause = "cable" } });

                Assert.False(moved.Failed, moved.Text);
            }
            finally
            {
                CoreHub.CommitManager.CommitClosing -= Closing;
            }

            Assert.True(waited, "the value was up for grabs before it was written");
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the lock was not released");
            Assert.Equal(McpHubFixture.UserId, CoreHub.ObjectManager.GetObjectByKey("DEV-1").AssigneeId);
        }

        /// <summary>
        /// Objects are created, tagged, commented and given files.
        /// </summary>
        [Fact]
        public void Content()
        {
            McpHubFixture.Initialize(nameof(Content));

            var created = McpHubFixture.Call("create_object", new { workspace = "DEV", @class = "Ticket", summary = "New", description = "a <b> & c", parent = "DEV-1" });

            Assert.False(created.Failed, created.Text);

            var key = created.Result.GetProperty("key").GetString();

            Assert.False(McpHubFixture.Call("add_tags", new { @object = key, tags = new[] { "Red", "blue" } }).Failed);
            Assert.False(McpHubFixture.Call("remove_tags", new { @object = key, tags = new[] { "RED" } }).Failed);

            var comment = McpHubFixture.Call("add_comment", new { @object = key, text = "Hello" }).Result.GetProperty("id").GetString();

            Assert.False(McpHubFixture.Call("add_comment", new { @object = key, text = "Reply", replyTo = comment }).Failed);
            Assert.True(McpHubFixture.Call("add_comment", new { @object = "DEV-2", text = "Reply", replyTo = comment }).Failed);

            var file = McpHubFixture.Call("add_attachment", new { @object = key, fileName = "../../notes.txt", base64 = Convert.ToBase64String("content"u8), contentType = "text/plain" });

            Assert.Equal("notes.txt", file.Result.GetProperty("fileName").GetString());
            Assert.Equal("content", McpHubFixture.Call("get_attachment", new { attachment = file.Result.GetProperty("id").GetString() }).Result.GetProperty("text").GetString());

            var read = McpHubFixture.Call("get_object", new { @object = key }).Result;

            Assert.Equal("a <b> & c", read.GetProperty("description").GetString());
            Assert.Equal("DEV-1", read.GetProperty("parent").GetString());
            Assert.Equal(["blue"], read.GetProperty("tags").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(2, McpHubFixture.Call("list_comments", new { @object = key }).Result.GetProperty("total").GetInt32());
        }

        /// <summary>
        /// A critical call changes nothing the first time, and its confirmation works once.
        /// </summary>
        [Fact]
        public void Confirmation_IsNeededAndSingleUse()
        {
            McpHubFixture.Initialize(nameof(Confirmation_IsNeededAndSingleUse));

            var confirmation = Confirmation("DEV-1");

            Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-1" }).Failed);

            var tool = McpHub.ToolManager.GetTool("delete_object");
            var call = new McpCall(null, McpHubFixture.UserId, McpHubFixture.Token(McpHubFixture.AllScopes), JsonSerializer.SerializeToElement(new { @object = "DEV-1", confirmation }));

            using (CoreHub.SessionManager.BeginIdentity(McpHubFixture.UserId))
            {
                var state = tool.Preview(call).State;

                Assert.Contains("expired", Assert.Throws<McpToolException>(() => McpConfirmations.Redeem(tool, call, state, DateTime.UtcNow.AddMinutes(6))).Message);

                McpConfirmations.Redeem(tool, call, state, DateTime.UtcNow);

                Assert.Contains("already used", Assert.Throws<McpToolException>(() => McpConfirmations.Redeem(tool, call, state, DateTime.UtcNow)).Message);
            }

            var (failed, text, _) = McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation = Confirmation("DEV-1") });

            Assert.False(failed, text);
            Assert.True(McpHubFixture.Call("get_object", new { @object = "DEV-1" }).Failed);
        }

        /// <summary>
        /// A confirmation is void for another object, argument, token or account, when it was
        /// altered, and once the object changed.
        /// </summary>
        [Fact]
        public void Confirmation_IsBound()
        {
            McpHubFixture.Initialize(nameof(Confirmation_IsBound));

            var confirmation = Confirmation("DEV-1");

            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-2", confirmation }).Failed);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", recursive = true, confirmation }).Failed);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation }, McpHubFixture.Token(McpHubFixture.AllScopes, Guid.NewGuid())).Failed);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation }, null, McpHubFixture.OtherId).Failed);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation = "A" + confirmation[1..] + "x" }).Failed);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation = "nonsense" }).Failed);

            McpHubFixture.Call("update_object", new { @object = "DEV-1", version = Version("DEV-1"), summary = "Changed since" });

            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1", confirmation }).Failed);
            Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-1" }).Failed);
            Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-2" }).Failed);
        }

        /// <summary>
        /// Runs a critical tool that was confirmed before something happened.
        /// </summary>
        /// <param name="name">The tool.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="between">What happens between the confirmation and the execution.</param>
        /// <returns>The refusal, or <see langword="null"/> when the tool did it.</returns>
        private static McpToolException Refused(string name, object arguments, Action between)
        {
            var tool = McpHub.ToolManager.GetTool(name);
            var call = new McpCall(null, McpHubFixture.UserId, McpHubFixture.Token(McpHubFixture.AllScopes), JsonSerializer.SerializeToElement(arguments));

            using (CoreHub.SessionManager.BeginIdentity(McpHubFixture.UserId))
            {
                call.Confirmed = tool.Preview(call);
            }

            between();

            using (CoreHub.SessionManager.BeginIdentity(McpHubFixture.UserId))
            {
                try
                {
                    return JsonSerializer.Serialize(tool.Run(call)).Contains("changed meanwhile") ? new McpToolException("changed meanwhile") : null;
                }
                catch (Exception ex) when (ex is McpToolException or InvalidOperationException)
                {
                    return new McpToolException(ex.Message);
                }
            }
        }

        /// <summary>
        /// A comment and a relation changed after the confirmation was checked stay; unchanged
        /// ones go.
        /// </summary>
        [Fact]
        public void CommentAndRelation_GoOnlyAsConfirmed()
        {
            McpHubFixture.Initialize(nameof(CommentAndRelation_GoOnlyAsConfirmed));

            var relation = Guid.NewGuid();

            // stored directly: the tool adding one needs the sitemap for its addresses
            using (var db = InMemoryDbContextFactory.Create(nameof(CommentAndRelation_GoOnlyAsConfirmed)))
            {
                db.ObjectRelations.Add(new ObjectRelation
                {
                    Id = relation,
                    SourceObjectId = db.Objects.Single(x => x.Key == "DEV-1").Id,
                    TargetObjectId = db.Objects.Single(x => x.Key == "DEV-2").Id,
                    TypeKey = "blocks",
                    Created = DateTime.UtcNow,
                    Updated = DateTime.UtcNow
                });
                db.SaveChanges();
            }

            var added = McpHubFixture.Call("add_comment", new { @object = "DEV-1", text = "Hello" });

            Assert.False(added.Failed, added.Text);

            var comment = added.Result.GetProperty("id").GetGuid();

            Assert.Contains("changed meanwhile", Refused("delete_comment", new { comment }, () =>
            {
                var edited = CoreHub.CommentManager.GetComment(comment);

                edited.Content = "Edited";
                CoreHub.CommentManager.Update(edited);
            })?.Message);
            Assert.Equal("Edited", CoreHub.CommentManager.GetComment(comment).Content);

            Assert.Contains("changed meanwhile", Refused("remove_relation", new { relation }, () =>
            {
                var edited = CoreHub.ObjectRelationManager.GetRelation(relation);

                edited.Comment = "Edited";
                CoreHub.ObjectRelationManager.Update(edited);
            })?.Message);
            Assert.NotNull(CoreHub.ObjectRelationManager.GetRelation(relation));

            Assert.Null(Refused("delete_comment", new { comment }, () => { }));
            Assert.Null(Refused("remove_relation", new { relation }, () => { }));
            Assert.Equal(CommentState.Deleted, CoreHub.CommentManager.GetComment(comment).State);
            Assert.Null(CoreHub.ObjectRelationManager.GetRelation(relation));
        }

        /// <summary>
        /// The comment of somebody else is not deleted, whatever the caller may do with the object.
        /// </summary>
        [Fact]
        public void DeleteComment_OfSomebodyElse_IsRefused()
        {
            McpHubFixture.Initialize(nameof(DeleteComment_OfSomebodyElse_IsRefused));

            var added = McpHubFixture.Call("add_comment", new { @object = "DEV-1", text = "Hello" });

            Assert.False(added.Failed, added.Text);

            var comment = added.Result.GetProperty("id").GetGuid();

            using (var db = InMemoryDbContextFactory.Create(nameof(DeleteComment_OfSomebodyElse_IsRefused)))
            {
                db.Comments.Single(x => x.Id == comment).AuthorId = McpHubFixture.OtherId;
                db.SaveChanges();
            }

            Assert.Throws<McpToolException>(() => Refused("delete_comment", new { comment }, () => { }));
            Assert.NotEqual(CommentState.Deleted, CoreHub.CommentManager.GetComment(comment).State);
        }

        /// <summary>
        /// A decision counts only for the object as it was shown when it was confirmed.
        /// </summary>
        [Fact]
        public void Decision_HoldsForTheObjectAsShown()
        {
            McpHubFixture.Initialize(nameof(Decision_HoldsForTheObjectAsShown));

            var policy = new ApprovalPolicy { Name = "Release", WorkspaceId = McpHubFixture.WorkspaceId, ClassId = McpHubFixture.ClassId, Steps = "Lead: any erika" };

            CoreHub.ApprovalManager.AddPolicy(policy);

            var approval = CoreHub.ApprovalManager.Request(CoreHub.ObjectManager.GetObjectByKey("DEV-1").Id, policy.Id, McpHubFixture.OtherId, null).Id;
            var arguments = new { approval, verdict = "approve" };

            Assert.Contains("changed meanwhile", Refused("decide_approval", arguments, () =>
                Assert.False(McpHubFixture.Call("update_object", new { @object = "DEV-1", version = Version("DEV-1"), summary = "Other" }).Failed))?.Message);
            Assert.Equal(ApprovalState.Pending, CoreHub.ApprovalManager.GetApproval(approval).State);
            Assert.Empty(CoreHub.ApprovalManager.GetApproval(approval).Decisions);

            Assert.Null(Refused("decide_approval", arguments, () => { }));
            Assert.Equal(ApprovalState.Approved, CoreHub.ApprovalManager.GetApproval(approval).State);
        }

        /// <summary>
        /// A change stored between the check of the confirmation and the execution is neither
        /// overwritten nor deleted.
        /// </summary>
        [Fact]
        public void Confirmation_HoldsUntilTheWrite()
        {
            McpHubFixture.Initialize(nameof(Confirmation_HoldsUntilTheWrite));

            void Change(string key, string summary) => Assert.False(McpHubFixture.Call("update_object", new { @object = key, version = Version(key), summary }).Failed);

            Assert.Contains("changed meanwhile", Refused("bulk_update_objects", new { objects = new[] { "DEV-1" }, addTags = new[] { "late" }, assignee = "Max Power" }, () => Change("DEV-1", "First"))?.Message);
            Assert.Contains("changed meanwhile", Refused("delete_object", new { @object = "DEV-1" }, () => Change("DEV-1", "Second"))?.Message);
            Assert.NotNull(Refused("delete_object", new { @object = "DEV-1", recursive = true }, () => Assert.False(McpHubFixture.Call("move_object", new { @object = "DEV-2", version = Version("DEV-2"), parent = "DEV-1" }).Failed)));
            Assert.Contains("changed meanwhile", Refused("delete_object", new { @object = "DEV-1", recursive = true }, () => Change("DEV-2", "Third"))?.Message);

            var kept = McpHubFixture.Call("get_object", new { @object = "DEV-1" });

            Assert.False(kept.Failed);
            Assert.Contains("Second", kept.Text);
            Assert.DoesNotContain("Max Power", kept.Text);
            Assert.DoesNotContain("late", kept.Text);
            Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-2" }).Failed);
        }

        /// <summary>
        /// A tree too large for the request is refused at the preview and never left to the worker.
        /// </summary>
        [Fact]
        public void Deletion_NeverRunsInTheBackground()
        {
            McpHubFixture.Initialize(nameof(Deletion_NeverRunsInTheBackground));

            Assert.False(McpHubFixture.Call("move_object", new { @object = "DEV-2", version = Version("DEV-2"), parent = "DEV-1" }).Failed);

            var property = typeof(CoreHub).GetProperty(nameof(CoreHub.HierarchySettings))!;
            var previous = CoreHub.HierarchySettings;
            var arguments = new Dictionary<string, object> { ["object"] = "DEV-1", ["recursive"] = true };

            arguments["confirmation"] = McpHubFixture.Call("delete_object", arguments).Result.GetProperty("confirmation").GetString();
            property.SetValue(null, new HierarchySettings { InlineLimit = 1 });

            try
            {
                Assert.Contains("at most 1", McpHubFixture.Call("delete_object", new { @object = "DEV-1", recursive = true }).Text);
                Assert.True(McpHubFixture.Call("delete_object", arguments).Failed);
                Assert.Equal(0, CoreHub.ObjectOperationManager.ProcessDue());
                Assert.False(McpHubFixture.Call("get_object", new { @object = "DEV-2" }).Failed);
            }
            finally
            {
                property.SetValue(null, previous);
            }
        }

        /// <summary>
        /// A tree is deleted only when asked for, and many objects are changed after one
        /// confirmation.
        /// </summary>
        [Fact]
        public void ManyObjects()
        {
            McpHubFixture.Initialize(nameof(ManyObjects));

            var arguments = new Dictionary<string, object> { ["objects"] = new[] { "DEV-1", "DEV-2" }, ["assignee"] = "Max Power", ["addTags"] = new[] { "bulk" } };
            var preview = McpHubFixture.Call("bulk_update_objects", arguments);

            Assert.False(preview.Failed, preview.Text);
            Assert.Equal(2, preview.Result.GetProperty("impact").GetProperty("count").GetInt32());

            arguments["confirmation"] = preview.Result.GetProperty("confirmation").GetString();

            var done = McpHubFixture.Call("bulk_update_objects", arguments);

            Assert.False(done.Failed, done.Text);
            Assert.Equal(2, done.Result.GetProperty("updated").GetArrayLength());
            Assert.Equal("Max Power", McpHubFixture.Call("get_object", new { @object = "DEV-2" }).Result.GetProperty("assignee").GetString());
            Assert.True(McpHubFixture.Call("bulk_update_objects", new { objects = Enumerable.Range(1, 6).Select(x => $"DEV-{x}") }).Failed);

            var moved = McpHubFixture.Call("move_object", new { @object = "DEV-2", version = Version("DEV-2"), parent = "DEV-1" });

            Assert.False(moved.Failed, moved.Text);
            Assert.True(McpHubFixture.Call("delete_object", new { @object = "DEV-1" }).Failed);

            var tree = McpHubFixture.Call("delete_object", new { @object = "DEV-1", recursive = true });

            Assert.False(tree.Failed, tree.Text);

            var deleted = McpHubFixture.Call("delete_object", new { @object = "DEV-1", recursive = true, confirmation = tree.Result.GetProperty("confirmation").GetString() });

            Assert.False(deleted.Failed, deleted.Text);
            Assert.True(McpHubFixture.Call("get_object", new { @object = "DEV-2" }).Failed);
        }
    }
}
