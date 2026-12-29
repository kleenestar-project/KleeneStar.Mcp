using KleeneStar.Core;
using KleeneStar.Core.WebContent;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using System;
using System.Linq;

namespace KleeneStar.Mcp.WebTool
{
    /// <summary>
    /// Creates an object of a kind another plugin brings, such as an appointment or a poll. The
    /// object is created like any other; what its kind adds comes from the plugin's
    /// <see cref="IObjectKindCreator"/>.
    /// </summary>
    /// <param name="creator">The creator of the kind.</param>
    internal sealed class CreateKindTool(IObjectKindCreator creator) : McpTool
    (
        NameOf(creator.Kind),
        "Create " + creator.Kind,
        creator.Description,
        McpScopes.WriteContent,
        McpEffect.Write,
        Declare(creator)
    )
    {
        /// <summary>
        /// Returns the name of the tool of a kind.
        /// </summary>
        /// <param name="kind">The key of the kind.</param>
        /// <returns>The name.</returns>
        public static string NameOf(string kind)
        {
            return "create_" + kind?.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// Runs the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The answer.</returns>
        public override object Run(McpCall call)
        {
            var @class = Class(call);

            McpContent.Demand(ContentAuthorization.MayCreateIn(@class.Id, call.Request));

            var parent = call.Text("parent") is { Length: > 0 } key ? McpContent.Object(key) : null;

            // refused before the object exists when an argument does not fit
            var complete = McpContent.Attempt(() => creator.Prepare(call, call.Request, call.IdentityId));
            var created = McpContent.Attempt(() => ObjectWriter.Create(@class, parent, UpdateObjectTool.Read(call), call.IdentityId));
            object details;

            try
            {
                details = complete(created);
            }
            catch (Exception ex)
            {
                McpHub.Log?.Exception(ex);

                // a client told no more than "failed" would call again and create a second one
                throw new McpToolException($"The {creator.Kind} {created.Key} was created, but not everything about it could be stored. Do not create it again; ask the user to complete it in the web interface.");
            }

            return new { key = created.Key, version = CoreHub.CommitManager.GetHeadNumber(created.Id), details };
        }

        /// <summary>
        /// Returns the class a call names, or the only one of the kind when it names none.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <returns>The class.</returns>
        private Class Class(McpCall call)
        {
            var name = call.Text("class")?.Trim();
            var classes = McpContent.Classes(McpContent.Workspace(call.Text("workspace")))
                .Where(x => string.Equals(x.Kind, creator.Kind, StringComparison.OrdinalIgnoreCase))
                .Where(x => x.State == ClassState.Active && !x.IsAbstract && !x.IsBlueprint)
                .ToList();
            var named = string.IsNullOrEmpty(name) ? classes : classes.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            var offer = classes.Count > 0 ? $"Possible: {string.Join(", ", classes.Select(x => x.Name))}." : "It takes none.";

            return named.Count switch
            {
                1 => named[0],
                0 => throw new McpToolException($"The workspace has no such class for objects of the kind '{creator.Kind}'. {offer}"),
                _ => throw new McpToolException($"Name one of the classes in 'class'. {offer}")
            };
        }

        /// <summary>
        /// Declares the arguments: those of every object, and those of the kind.
        /// </summary>
        /// <param name="creator">The creator.</param>
        /// <returns>The arguments.</returns>
        private static McpParameter[] Declare(IObjectKindCreator creator)
        {
            return
            [
                new McpParameter("workspace", McpType.String, "The key of the workspace.", true),
                new McpParameter("class", McpType.String, $"The name of the class. Needed only when the workspace has several of the kind '{creator.Kind}'."),
                new McpParameter("summary", McpType.String, "The summary.", true),
                .. creator.Arguments.Select(x => new McpParameter(x.Name, x.Type switch
                {
                    ObjectArgumentType.Flag => McpType.Boolean,
                    ObjectArgumentType.List => McpType.Strings,
                    _ => McpType.String
                }, x.Description, x.Required, x.Options)),
                new McpParameter("description", McpType.String, "The description, as plain text."),
                new McpParameter("parent", McpType.String, "The key of the parent object."),
                new McpParameter("assignee", McpType.String, "The name of an account."),
                new McpParameter("securityLevel", McpType.String, "The name of a security level."),
                new McpParameter("fields", McpType.Map, "Field values by field name, as get_class describes them. References take object keys, several separated by semicolons.")
            ];
        }
    }
}
