using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebPermission;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using WebExpress.WebIndex.Queries;
using ObjectEntity = KleeneStar.Model.Entities.Object;
using WebExpress.WebCore.Internationalization;

namespace KleeneStar.Mcp.WebTool
{
    /// <summary>
    /// Resolves what the arguments of the tools name and writes the content the way a model
    /// reads it: plain text, names instead of ids, no secrets.
    /// </summary>
    /// <remarks>
    /// Everything is read through the core's managers as the owner of the token, so what the
    /// web interface hides does not exist here either.
    /// </remarks>
    internal static class McpContent
    {
        /// <summary>
        /// The argument naming an object.
        /// </summary>
        public static readonly McpParameter ObjectParameter = new("object", McpType.String, "The key of the object, for example DEV-42.", true);

        /// <summary>
        /// The argument naming the version a change is based on.
        /// </summary>
        public static readonly McpParameter VersionParameter = new("version", McpType.Integer, "The version get_object returned. The change is refused when somebody changed the object since.", true);

        /// <summary>
        /// The argument limiting a list.
        /// </summary>
        public static readonly McpParameter LimitParameter = new("limit", McpType.Integer, "The most entries to return (default 25).");

        /// <summary>
        /// The argument skipping entries of a list.
        /// </summary>
        public static readonly McpParameter OffsetParameter = new("offset", McpType.Integer, "The entries to skip, for the next page.");

        /// <summary>
        /// Returns an object the caller may read.
        /// </summary>
        /// <param name="key">The key or id.</param>
        /// <returns>The object.</returns>
        /// <exception cref="McpToolException">There is none the caller may read.</exception>
        public static ObjectEntity Object(string key)
        {
            return ObjectMove.Resolve(key?.Trim()) ?? throw new McpToolException($"There is no object '{key}'.");
        }

        /// <summary>
        /// Returns the object a call names, refusing a caller who may not do something to it.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="permission">The permission, or <see langword="null"/> for changing it.</param>
        /// <returns>The object.</returns>
        public static ObjectEntity Writable(McpCall call, Type permission = null)
        {
            var @object = Object(call.Text("object"));

            Demand(ContentAuthorization.MayWrite(@object, call.Request, permission));

            return @object;
        }

        /// <summary>
        /// Refuses a caller without a permission.
        /// </summary>
        /// <param name="granted">Whether they hold it.</param>
        public static void Demand(bool granted)
        {
            if (!granted)
            {
                throw new McpToolException("You do not have the permission for this.");
            }
        }

        /// <summary>
        /// Returns a workspace the caller may read.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The workspace.</returns>
        public static Workspace Workspace(string key)
        {
            var workspace = string.IsNullOrWhiteSpace(key) ? null : CoreHub.WorkspaceManager.GetWorkspaceByKey(key.Trim());

            return workspace is not null && ContentVisibility.MayRead(workspace.Id)
                ? workspace
                : throw new McpToolException($"There is no workspace '{key}'.");
        }

        /// <summary>
        /// Returns the classes of a workspace whose objects the caller may read.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <returns>The classes, ordered by name.</returns>
        public static List<Class> Classes(Workspace workspace)
        {
            var id = workspace.Id;

            return [.. CoreHub.ClassManager.GetClasses(new Query<Class>().WhereEquals(x => x.WorkspaceId, id))
                .Where(x => ContentVisibility.MayReadObjectsOf(x.Id))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)];
        }

        /// <summary>
        /// Returns the class a call names by its workspace and name.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The class.</returns>
        public static Class Class(McpCall call)
        {
            var name = call.Text("class")?.Trim();

            return Classes(Workspace(call.Text("workspace"))).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new McpToolException($"The workspace has no class '{name}'.");
        }

        /// <summary>
        /// Cuts a page out of a list.
        /// </summary>
        /// <typeparam name="T">The type of the entries.</typeparam>
        /// <param name="call">The call.</param>
        /// <param name="items">All entries.</param>
        /// <param name="map">Writes one entry.</param>
        /// <returns>The page, with the total.</returns>
        public static object Page<T>(McpCall call, IEnumerable<T> items, Func<T, object> map)
        {
            var all = items as IReadOnlyCollection<T> ?? [.. items];
            var offset = call.Number("offset", 0);
            var page = all.Skip(offset).Take(Limit(call)).Select(map).ToList();

            return new { total = all.Count, offset, items = page, more = offset + page.Count < all.Count };
        }

        /// <summary>
        /// Returns how many entries a call may list.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The number.</returns>
        public static int Limit(McpCall call)
        {
            return call.Number("limit", 25, 1, Math.Max(1, McpHub.Settings.MaxPageSize));
        }

        /// <summary>
        /// Writes objects as rows, with their status.
        /// </summary>
        /// <param name="objects">The objects.</param>
        /// <returns>The rows.</returns>
        public static List<object> Rows(IReadOnlyCollection<ObjectEntity> objects)
        {
            var fields = objects.Select(x => x.ClassId).Distinct().ToDictionary(x => x, x => ClassFields.Active(x).Where(f => f.FieldType == FieldType.Workflow).ToList());
            var data = CoreHub.ValueManager.GetData(objects.Select(x => x.Id), fields.Values.SelectMany(x => x).Select(x => x.Id).Distinct());

            return [.. objects.Select(x => (object)new
            {
                key = x.Key,
                summary = x.Summary,
                @class = CoreHub.ClassManager.GetClass(x.ClassId)?.Name,
                kind = x.Kind,
                workspace = CoreHub.WorkspaceManager.GetWorkspace(x.WorkspaceId)?.Key,
                status = fields[x.ClassId].Select(f => Value(f, data.GetValueOrDefault((x.Id, f.Id)))).FirstOrDefault(v => v is not null),
                assignee = Name(x.AssigneeId),
                archived = x.State == WorkspaceState.Archived ? true : (bool?)null,
                updated = Moment(x.Updated)
            })];
        }

        /// <summary>
        /// Writes a field value for reading. A password never leaves, whatever the caller may do.
        /// </summary>
        /// <param name="field">The field, or <see langword="null"/> when it is gone.</param>
        /// <param name="data">The stored value.</param>
        /// <returns>The text, or <see langword="null"/> for an empty one.</returns>
        public static string Value(Field field, string data)
        {
            if (string.IsNullOrWhiteSpace(data))
            {
                return null;
            }

            // a text field may hold an editor document as well as a rich text field
            if (field is not null && field.FieldType is not FieldType.Password && ProseText.IsDocument(data))
            {
                return Plain(data);
            }

            switch (field?.FieldType)
            {
                // without its field nobody can tell whether the value is a secret
                case null:
                    return "(not shown)";

                case FieldType.Password:
                    return "(secret, not shown)";

                case FieldType.Avatar:
                    return "(picture)";

                case FieldType.Date:
                    return data;

                case FieldType.Boolean:
                    return FieldValueForm.IsTrue(data) ? "true" : "false";

                case FieldType.RichText:
                    return ProseText.IsEmpty(data) ? null : ProseText.ToPlainText(data);

                case FieldType.Reference:
                    var parts = data.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                    return string.Join("; ", parts.Select(x => Guid.TryParse(x, out var id) ? CoreHub.ObjectManager.GetObject(id)?.Key ?? "(not visible)" : x));

                default:
                    var text = ObjectValueFormat.Format((WebExpress.WebCore.WebMessage.IRequest)null, field, data);

                    return text == ObjectValueFormat.Empty ? null : text;
            }
        }

        /// <summary>
        /// Translates a text that is stored as an internationalization key, as the built-in
        /// relation types store theirs.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="text">The text or its key.</param>
        /// <returns>The text in the caller's language.</returns>
        public static string Translate(McpCall call, string text)
        {
            return string.IsNullOrWhiteSpace(text) ? null : I18N.Translate(call.Request, text);
        }

        /// <summary>
        /// Writes an editor document, a workbook or a plain text as plain text.
        /// </summary>
        /// <param name="text">The stored text.</param>
        /// <returns>The plain text, or <see langword="null"/> for an empty one.</returns>
        public static string Plain(string text)
        {
            if (WorkbookText.IsWorkbook(text))
            {
                return WorkbookText.ToPlainText(WorkbookText.Read(text));
            }

            return ProseText.IsEmpty(text) ? null : ProseText.ToPlainText(text);
        }

        /// <summary>
        /// Returns the name of an account.
        /// </summary>
        /// <param name="id">The id, or <see langword="null"/>.</param>
        /// <returns>The name, or <see langword="null"/>.</returns>
        public static string Name(Guid? id)
        {
            return id is { } identityId && identityId != Guid.Empty ? CoreHub.IdentityManager.GetIdentity(identityId)?.Name : null;
        }

        /// <summary>
        /// Writes a point in time.
        /// </summary>
        /// <param name="value">The time, in UTC.</param>
        /// <returns>The text.</returns>
        public static string Moment(DateTime? value)
        {
            return value is { } time ? DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : null;
        }

        /// <summary>
        /// Returns the state of objects a confirmation is bound to: their ids and versions.
        /// </summary>
        /// <param name="versions">The versions by object id.</param>
        /// <returns>The state.</returns>
        public static string State(IReadOnlyDictionary<Guid, int> versions)
        {
            return string.Join(";", versions.OrderBy(x => x.Key).Select(x => $"{x.Key:N}:{x.Value}"));
        }

        /// <summary>
        /// Reads the versions of objects.
        /// </summary>
        /// <param name="objects">The objects.</param>
        /// <returns>The versions by object id.</returns>
        public static IReadOnlyDictionary<Guid, int> Versions(IEnumerable<ObjectEntity> objects)
        {
            return objects.ToDictionary(x => x.Id, x => CoreHub.CommitManager.GetHeadNumber(x.Id));
        }

        /// <summary>
        /// Runs a change whose rules the managers check, and turns their refusal into one the
        /// caller reads.
        /// </summary>
        /// <typeparam name="T">The type of the result.</typeparam>
        /// <param name="change">The change.</param>
        /// <returns>The result.</returns>
        public static T Attempt<T>(Func<T> change)
        {
            try
            {
                return change();
            }
            catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException) && ex.Source?.StartsWith("KleeneStar", StringComparison.Ordinal) == true)
            {
                throw new McpToolException(ex.Message);
            }
        }
    }
}
