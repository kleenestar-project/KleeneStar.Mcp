using KleeneStar.Calendar;
using KleeneStar.Core.WebContent;
using KleeneStar.Core.WebManager;
using KleeneStar.Mcp.WebManager;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using KleeneStar.Model.Settings;
using KleeneStar.Poll;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using WebExpress.WebCore;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace KleeneStar.Mcp.Test.Fixture
{
    /// <summary>
    /// Wires the core, this plugin and those bringing further kinds of objects to an isolated
    /// in-memory database and speaks the protocol to the server the way a client does.
    /// </summary>
    internal static class McpHubFixture
    {
        /// <summary>
        /// The workspace of the seed.
        /// </summary>
        public static readonly Guid WorkspaceId = Guid.Parse("4B000000-0000-0000-0000-000000000001");

        /// <summary>
        /// The class of the seed.
        /// </summary>
        public static readonly Guid ClassId = Guid.Parse("4B000000-0000-0000-0000-000000000002");

        /// <summary>
        /// An ordinary account.
        /// </summary>
        public static readonly Guid UserId = Guid.Parse("4B000000-0000-0000-0000-000000000003");

        /// <summary>
        /// Another ordinary account.
        /// </summary>
        public static readonly Guid OtherId = Guid.Parse("4B000000-0000-0000-0000-000000000004");

        /// <summary>
        /// A security level the accounts are not cleared for.
        /// </summary>
        public static readonly Guid SecretLevelId = Guid.Parse("4B000000-0000-0000-0000-000000000005");

        /// <summary>
        /// All scopes the tools ask for.
        /// </summary>
        public const string AllScopes = "read:tickets write:tickets read:workflows read:forms read:structure";

        /// <summary>
        /// Points the model at a new database, builds every manager and seeds a class with a
        /// workflow, a password field and three objects, one of them closed by its level.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="writes">Whether the installation allows changes.</param>
        public static void Initialize(string database, bool writes = true)
        {
            ObjectPathIndex.Disable();

            ModelHub.DatabaseSettings = new DatabaseSettings
            {
                Assembly = typeof(McpHubFixture).Assembly.GetName().Name,
                ConnectionString = database
            };

            foreach (var hub in new[] { typeof(CoreHub), typeof(McpHub), typeof(CalendarHub), typeof(PollHub) })
            {
                foreach (var field in hub.GetFields(BindingFlags.NonPublic | BindingFlags.Static))
                {
                    var ctor = field.FieldType.IsClass && !field.FieldType.IsAbstract && typeof(IComponentManager).IsAssignableFrom(field.FieldType)
                        ? field.FieldType.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(IComponentHub), typeof(IHttpServerContext)], null)
                        : null;

                    if (ctor is not null)
                    {
                        field.SetValue(null, ctor.Invoke([null, null]));
                    }
                }
            }

            McpHub.Settings = new McpSettings { AllowWrites = writes, MaxBulk = 5 };
            McpHub.RateLimiter = new McpRateLimiter();

            // found the way a host finds them, so a creator that breaks the convention is missing here too
            using var creators = new PluginTypeCatalog<IObjectKindCreator>(x => x.Kind);

            creators.Collect(typeof(CalendarHub).Assembly);
            creators.Collect(typeof(PollHub).Assembly);

            foreach (var creator in creators.Items)
            {
                ((McpToolManager)McpHub.ToolManager).Register(creator);
            }

            Guid category = Guid.NewGuid(), open = Guid.NewGuid(), done = Guid.NewGuid(), workflow = Guid.NewGuid(), status = Guid.NewGuid(), password = Guid.NewGuid();

            using var db = InMemoryDbContextFactory.Create(database);

            db.Workspaces.Add(new Workspace { Id = WorkspaceId, Key = "DEV", Name = "Development" });
            db.Classes.Add(new Class { Id = ClassId, Name = "Ticket", WorkspaceId = WorkspaceId, Kind = ObjectKind.Issue });
            db.Identities.AddRange
            (
                new Identity { Id = UserId, Name = "Erika Mustermann", UserName = "erika", Email = "erika@example.com", PasswordHash = "$hash-of-erika$", ExternalSubject = "subject-of-erika" },
                new Identity { Id = OtherId, Name = "Max Power", UserName = "max", Email = "max@example.com", PasswordHash = "$hash-of-max$" }
            );
            db.SecurityLevels.Add(new SecurityLevel { Id = SecretLevelId, Name = "Board", ClassId = ClassId });
            db.StatusCategories.Add(new StatusCategory { Id = category, Name = "ToDo", Color = "#fff", IsDefault = true });
            db.Statuses.AddRange
            (
                new Status { Id = open, Name = "Open", ClassId = ClassId, CategoryId = category, State = StatusState.Active },
                new Status { Id = done, Name = "Done", ClassId = ClassId, CategoryId = category, State = StatusState.Active }
            );
            db.Workflows.Add(new Workflow
            {
                Id = workflow,
                Name = "Lifecycle",
                ClassId = ClassId,
                State = WorkflowState.Active,
                WorkflowStatuses = [new WorkflowStatus { StatusId = open, IsStart = true }, new WorkflowStatus { StatusId = done, IsEnd = true }]
            });
            db.Transitions.Add(new Transition { Name = "Close", WorkflowId = workflow, SourceId = open, TargetId = done, State = TransitionState.Active });
            db.Fields.AddRange
            (
                new Field { Id = status, Name = "Status", ClassId = ClassId, FieldType = FieldType.Workflow, WorkflowId = workflow },
                new Field { Id = password, Name = "Key", ClassId = ClassId, FieldType = FieldType.Password },
                new Field { Id = Guid.NewGuid(), Name = "Cause", ClassId = ClassId, FieldType = FieldType.Text }
            );

            foreach (var (number, level) in new[] { (1, (Guid?)null), (2, null), (3, SecretLevelId) })
            {
                var id = Guid.NewGuid();

                db.Objects.Add(new Model.Entities.Object { Id = id, Key = $"DEV-{number}", Summary = $"Object {number}", WorkspaceId = WorkspaceId, ClassId = ClassId, Kind = ObjectKind.Issue, SecurityLevelId = level, Created = DateTime.UtcNow, Updated = DateTime.UtcNow });
                db.Values.AddRange
                (
                    new Value { ObjectId = id, FieldId = status, Data = "Open" },
                    new Value { ObjectId = id, FieldId = password, Data = "top-secret-value" }
                );
            }

            db.SaveChanges();
        }

        /// <summary>
        /// Sends a message of the current revision.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <param name="parameters">The parameters, or <see langword="null"/>.</param>
        /// <param name="token">The token, or <see langword="null"/> for one with every scope.</param>
        /// <param name="headers">Changes the headers, or <see langword="null"/>.</param>
        /// <param name="identityId">The account, or <see langword="null"/> for the ordinary one.</param>
        /// <returns>The answer and its document.</returns>
        public static (McpAnswer Answer, JsonElement Json) Send(string method, Dictionary<string, object> parameters = null, AccessToken token = null, Action<Dictionary<string, string>> headers = null, Guid? identityId = null)
        {
            parameters = new(parameters ?? [])
            {
                ["_meta"] = new Dictionary<string, object>
                {
                    ["io.modelcontextprotocol/protocolVersion"] = McpServer.Current,
                    ["io.modelcontextprotocol/clientCapabilities"] = new { }
                }
            };

            var header = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["MCP-Protocol-Version"] = McpServer.Current, ["Mcp-Method"] = method };

            if (parameters.TryGetValue("name", out var name))
            {
                header["Mcp-Name"] = name.ToString();
            }

            headers?.Invoke(header);

            return Post(new { jsonrpc = "2.0", id = 1, method, @params = parameters }, header, token, identityId);
        }

        /// <summary>
        /// Sends a message as it is.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="headers">The headers.</param>
        /// <param name="token">The token.</param>
        /// <param name="identityId">The account.</param>
        /// <returns>The answer and its document.</returns>
        public static (McpAnswer Answer, JsonElement Json) Post(object message, Dictionary<string, string> headers = null, AccessToken token = null, Guid? identityId = null)
        {
            var id = identityId ?? UserId;

            using (CoreHub.SessionManager.BeginIdentity(id))
            {
                var body = Encoding.UTF8.GetBytes(message as string ?? JsonSerializer.Serialize(message));
                var answer = McpServer.Handle(body, x => headers?.GetValueOrDefault(x), null, id, token ?? Token(AllScopes));

                return (answer, answer.Body is null ? default : JsonDocument.Parse(answer.Body).RootElement.Clone());
            }
        }

        /// <summary>
        /// Calls a tool.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="arguments">The arguments, as an anonymous object.</param>
        /// <param name="token">The token.</param>
        /// <param name="identityId">The account.</param>
        /// <returns>Whether the tool refused, its text and its structured answer.</returns>
        public static (bool Failed, string Text, JsonElement Result) Call(string tool, object arguments = null, AccessToken token = null, Guid? identityId = null)
        {
            var (answer, json) = Send("tools/call", new() { ["name"] = tool, ["arguments"] = arguments ?? new { } }, token, null, identityId);

            Assert.True(json.TryGetProperty("result", out var result), answer.Body);

            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString(), result.TryGetProperty("structuredContent", out var content) ? content : default);
        }

        private static readonly Guid _tokenId = Guid.NewGuid();

        /// <summary>
        /// Builds a token.
        /// </summary>
        /// <param name="scopes">The scopes.</param>
        /// <param name="id">The id, or <see langword="null"/> for always the same.</param>
        /// <returns>The token.</returns>
        public static AccessToken Token(string scopes, Guid? id = null)
        {
            return new AccessToken { Id = id ?? _tokenId, OwnerId = UserId, Scopes = scopes };
        }
    }

    /// <summary>
    /// The provider the model loads by the fixture's assembly name.
    /// </summary>
    public static class InMemoryDbContextFactory
    {
        private static readonly ConcurrentDictionary<string, DbContextOptions<KleeneStarDbContext>> _options = new();

        /// <summary>
        /// Creates a context over the named in-memory database.
        /// </summary>
        /// <param name="connectionString">The database name.</param>
        /// <returns>The context.</returns>
        public static KleeneStarDbContext Create(string connectionString)
        {
            return new KleeneStarDbContext(_options.GetOrAdd(connectionString, name => new DbContextOptionsBuilder<KleeneStarDbContext>()
                .UseInMemoryDatabase(name)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options));
        }
    }
}
