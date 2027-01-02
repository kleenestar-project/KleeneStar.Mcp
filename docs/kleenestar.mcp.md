![KleeneStar](https://raw.githubusercontent.com/kleenestar-project/.github/main/docs/assets/img/banner.png)

# KleeneStar MCP Server

The plugin `KleeneStar.Mcp` serves the Model Context Protocol (MCP), through which AI clients call tools of another system. A client works on **content**; **structure, configuration and administration are read only**. This is no matter of permission: no tool for changing them exists, and `UnitTestMcpServer.WriteTools_ArePinned` fails when one that changes anything is added unnoticed.

## Endpoint and protocol

`POST /kleenestar/kleenestar.mcp/api/1/mcp`, one JSON-RPC message per request, answered as `application/json`. The server keeps no session, so every replica answers every request. `GET` and `DELETE` answer `405`.

- **Revision 2026-07-28** ([specification](https://modelcontextprotocol.io/specification/2026-07-28/changelog)): `server/discover`, `tools/list`, `tools/call`. Every request carries `io.modelcontextprotocol/protocolVersion` and `…/clientCapabilities` in `_meta`; the headers `MCP-Protocol-Version`, `Mcp-Method` and, for a call, `Mcp-Name` have to match the message (`400`, `-32020` otherwise).
- **Revisions 2025-11-25, 2025-06-18 and 2025-03-26**: `initialize`, `notifications/initialized`, `ping`, `tools/list`, `tools/call`. No session id is issued.
- A refusal of a tool (no permission, unknown object, stale version, invalid value) is a result with `isError`; only a message the protocol does not allow is a protocol error. What went wrong inside goes to the log, the client learns that the call failed.

## Who is calling

A **personal access token** as `Authorization: Bearer`; without one the answer is `401`. A credential in a cookie does not count, so no web page can act through the sign-in of its visitor. A request naming an `Origin` is answered only when it stands in `AllowedOrigins`.

The tokens are KleeneStar's own and no OAuth access tokens: a client that insists on the OAuth flow of the specification cannot connect. Revoking a token takes effect with the next call.

Each token may send `MaxRequestsPerMinute` requests within any sixty seconds (`McpRateLimiter`). One more is answered with `429`, the header `Retry-After` and the JSON-RPC error `-32000`, before anything of it is read. Every message of a valid token counts, a read or an invalid one included; a refused one does not, so a client that keeps trying is let in as soon as the oldest request is a minute old. Two tokens of one account have a limit each. The requests are counted in memory: each replica counts its own, and a restart begins anew.

`tools/list` offers what the token's scopes cover; calling another tool answers `403` with `insufficient_scope`. The endpoint judges the scopes itself, which is what the core's `[TokenScoped]` says: every MCP message is a `POST`, a read included.

## Tools

### Reading content

|Tool                  |Purpose                                                                                                                                                      |Scope
|----------------------|-------------------------------------------------------------------------------------------------------------------------------------------------------------|--------------
|`search_objects`      |Finds objects by a WQL query, by a saved search or by words in the summary                                                                                   |`read:tickets`
|`get_object`          |Reads one object: summary, description, field values, tags, parent, children, the transitions the caller may execute, and the 'version' a change has to name |`read:tickets`
|`list_comments`       |Reads the comments of an object, oldest first                                                                                                                |`read:tickets`
|`list_attachments`    |Lists the files attached to an object, every version                                                                                                         |`read:tickets`
|`get_attachment`      |Reads one attachment: text files as text, anything else in Base64                                                                                            |`read:tickets`
|`list_relations`      |Lists the relations of an object                                                                                                                             |`read:tickets`
|`get_history`         |Reads the changes of an object, newest first: who changed which field from what to what, and whether it happened through MCP                                 |`read:tickets`
|`list_saved_searches` |Lists the caller's saved searches and those shared with them                                                                                                 |`read:tickets`
|`list_approvals`      |Lists the approvals of an object, or without an object those waiting for a decision of the caller                                                            |`read:tickets`

### Reading structure

|Tool                  |Purpose                                                                                                                                              |Scope
|----------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------|---------------------
|`list_workspaces`     |Lists the workspaces the caller may read, with their keys                                                                                            |`read:structure`
|`list_classes`        |Lists the classes of a workspace: the types its objects have                                                                                         |`read:structure`
|`get_class`           |Describes a class: its fields with types, options and rules, its statuses, the classes allowed beneath it and the security levels the caller may set |`read:structure`
|`get_workflows`       |Reads the workflows of a class: statuses, transitions, guards and validators                                                                         |`read:workflows`
|`get_forms`           |Reads the forms of a class with their tabs, groups and fields                                                                                        |`read:forms`
|`list_slas`           |Lists the service level agreements of a class with their targets, scope and escalations                                                              |`read:structure`
|`list_relation_types` |Lists the active types two objects can be related by                                                                                                 |`read:structure`
|`list_users`          |Lists the active accounts by name, for assigning                                                                                                     |`read:structure`
|`list_groups`         |Lists the groups with their members                                                                                                                  |`read:structure`
|`list_permissions`    |Lists which group, organization or account holds which policy on a workspace, or on one of its classes                                               |`read:structure`
|`read_configuration`  |Reads configuration that installed plugins offer for a workspace, for example its automations                                                        |`read:structure`

`get_workflows`, `get_forms`, `list_slas` and `list_permissions` ask for the permission their page in the web interface asks for, `list_groups` for an administrator. `list_users` gives names to everybody but the accounts of a tenant, and the rest of an account to administrators. A plugin adds its configuration with a public sealed `IStructureSource` (`KleeneStar.Core.WebStructure`); `KleeneStar.Automation` ships `automations`.

### Writing content

|Tool                |Purpose                                                                            |Scope
|--------------------|-----------------------------------------------------------------------------------|-------------------
|`create_object`     |Creates an object of a class                                                       |`write:tickets`
|`create_appointment`|Plans an appointment, a single one or a series (`KleeneStar.Calendar`)             |`write:tickets`
|`create_poll`       |Creates a poll with its options (`KleeneStar.Poll`)                                |`write:tickets`
|`update_object`     |Changes the summary, description, assignee, security level or fields of one object |`write:tickets`
|`move_object`       |Moves an object under another parent of its workspace, or to the top level         |`write:tickets`
|`transition_object` |Moves an object to another status of its workflow                                  |`write:tickets`
|`add_comment`       |Writes a comment on an object, or a reply to one, in the name of the caller        |`write:tickets`
|`add_tags`          |Adds tags to an object                                                             |`write:tickets`
|`remove_tags`       |Removes tags from an object                                                        |`write:tickets`
|`add_relation`      |Relates two objects by a type from list_relation_types                             |`write:tickets`
|`add_attachment`    |Attaches a file to an object                                                       |`write:tickets`

### Objects of other plugins' kinds

An appointment needs a time and a poll its options, which the core does not know. A plugin lets objects of its kind be created with a public sealed `IObjectKindCreator` (`KleeneStar.Core.WebContent`); the server makes the tool `create_{kind}` of it, and without the plugin there is none. The arguments of every object (workspace, class, summary, description, parent, assignee, security level, fields) are the server's, `class` being needed only when the workspace has several of the kind. The object is written by `ObjectWriter` as with `create_object`; the creator checks its own arguments before that and stores its part afterwards. Should that part fail, the answer names the object, so that the client does not create it twice.

- **`create_appointment`**: `start`, `end`, `timeZone`, `location`, `recurrence` (RFC 5545), `participants` (accounts), `guests`, `resources` (keys of assets), `ignoreConflicts`. A day without a time plans whole days. The caller organizes and attends. A resource that is taken is refused unless `ignoreConflicts` is set; busy participants are named in the answer. A member of a tenant invites colleagues of the own tenant only.
- **`create_poll`**: `type` (`schedule`, `decision` and what plugins add), `options`, `multipleChoice`, `allowMaybe`, `anonymous`, `hideResults`, `deadline`, `timeZone`. The dates of a schedule poll are written like in its dialog, the days as `2027-01-15`.

Times are taken in ISO 8601 only and refused otherwise, because a client cannot see what a guess made of them. Without `timeZone` they are in the caller's zone.

### Critical changes

|Tool                  |Purpose                                                                                   |Scope
|----------------------|------------------------------------------------------------------------------------------|-----------------
|`delete_object`       |Deletes an object for good, with its comments, attachments and relations                  |`write:tickets`
|`bulk_update_objects` |Sets the same assignee, security level or fields on several objects, or adds tags to them |`write:tickets`
|`decide_approval`     |Approves or rejects an approval that waits for the caller                                 |`write:tickets`
|`delete_comment`      |Deletes the text of a comment the caller wrote                                            |`write:tickets`
|`remove_relation`     |Removes a relation between two objects                                                    |`write:tickets`

Attachments cannot be deleted, as in the web interface. The schedule of an appointment and the options and votes of a poll can neither be read nor changed afterwards; the other tools see the object only. A spreadsheet cannot be written as text.

A tool is a public sealed `IMcpTool` with a public parameterless constructor; any plugin may ship some, for content only.

## What is never returned

Password hashes, tokens, subjects of external sources, storage paths and the values of password fields, in objects and history alike; the value of a field that no longer exists is withheld, because nobody can tell whether it was a secret. An object the caller may not read answers like one that does not exist, and relations to it are left out.

## Changing content

- **Switch.** `AllowWrites` is `false` as shipped. Then the changing tools are neither listed nor callable.
- **Version.** `get_object` returns `version`, the number of the last commit. `update_object`, `transition_object` and `move_object` have to name it. It is compared in the transaction that writes (moving: before it, with the parent compared under the lock of the hierarchy). A conflict writes nothing. Comments, attachments and tags are only added to or taken from, so they overwrite nothing unseen.
- **Rules.** `ObjectWriter` checks fields, required and unique values, references, parents and security levels; transitions run through `WorkflowManager` with guards, validators and post functions. A transition that carries values writes both in one commit and holds `ObjectWriteRules.HoldUnique` until that is written.
- **Attribution.** The change is the user's; its commit and its audit events carry the origin `Mcp`, the audit events the tool as agent (`mcp:update_object`).

### Confirmation

The first call of a critical tool changes nothing and returns the impact with a `confirmation`. The same call with it carries the change out. The confirmation is signed (HMAC with a key derived from `WebExpress:Authentication:SigningKey`), valid for five minutes and bound to the account, the token, the tool, its arguments and the versions of the objects concerned. Its use is recorded in the database (`McpConfirmation`), so it works once, on any replica.

It proves that the impact was worked out and handed to the client - **not that a person read it**. Whether a client asks its user is up to the client.

A deletion and a bulk change reach at most `MaxBulk` objects; a deletion also at most `Hierarchy:InlineLimit` of the core, so that it never goes on in the background. Every critical tool writes on the state that was confirmed (`McpCall.Basis`), compared once more with the write: an object, an approval, a comment or a relation changed after the confirmation was checked is refused. A bulk change writes object by object and reports those that failed. A deletion that meets such a change after it began stops there and says how many objects are gone.

## Settings

`Plugins:kleenestar.mcp`, read at start; environment variables win (`WEBEXPRESS_Plugins__kleenestar.mcp__AllowWrites=true`).

|Setting                  |Default |Meaning
|-------------------------|--------|--------------------------------------------
|`Enabled`                |`true`  |`false`: the address answers `404`
|`AllowWrites`            |`false` |Whether the changing tools exist
|`AllowedOrigins`         |none    |Origins of web pages that may call
|`MaxRequestsPerMinute`   |`120`   |Most requests of one access token within a minute, `0` for any number
|`MaxPageSize`            |`100`   |Most entries of one answer
|`MaxBulk`                |`50`    |Most objects of one bulk change or deletion
|`MaxAttachmentKilobytes` |`5120`  |Largest attachment read or written

*Settings → MCP* (administrators) shows the settings in effect, the address and the tools. It changes nothing.

## Known gaps

- Texts of objects and comments are written by people and reach the model as they are; a text may try to instruct it. The server says so in its instructions, the client has to guard against it.
- The commit of a transition and the effects of its post functions are not one transaction: when somebody changes the object within the same moment, the transition is refused although a post function may have acted.
- The rate limit holds per replica: behind a load balancer a token reaches up to the limit times the number of replicas. Requests without a valid token are not limited here.
