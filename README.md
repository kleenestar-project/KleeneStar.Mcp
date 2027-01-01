![KleeneStar](https://raw.githubusercontent.com/kleenestar-project/.github/main/docs/assets/img/banner.png)

# KleeneStar.Mcp - KleeneStar for AI Clients

**KleeneStar.Mcp** is an optional plugin that lets AI clients work with **KleeneStar** through the [Model Context Protocol](https://modelcontextprotocol.io/). A client searches, reads and maintains content in the name of a user, with the user's permissions and nothing more.

## What It Offers

- **Content, read and write** - objects with their fields, relations, comments, attachments, tags, workflow transitions and approval decisions; appointments and polls can be created where their plugins are installed.
- **Structure, read only** - workspaces, classes, fields, forms, workflows, service levels, automations, accounts, groups and grants. There is no tool that changes them, for administrators either.
- **The rules of the web interface** - every call acts as the owner of a personal access token and passes the same checks of permissions, security levels, required fields and workflow rules.
- **Safe changes** - changing is off until the installation allows it; a change names the version it is based on and is refused when somebody was faster; deleting, bulk changes and approval decisions need a second, confirmed call.
- **A limit per token** - a client that sends too many requests within a minute is refused until it slows down.
- **Traceable** - every change stands in the history and the audit log under the user's name, marked as made through MCP.

## Connecting a Client

1. Create a personal access token in the profile, with the scopes the client needs.
2. Enter the address in the client and pass the token as a header:

```
https://<installation>/kleenestar/kleenestar.mcp/api/1/mcp
Authorization: Bearer <token>
```

With Claude Code, for example:

```
claude mcp add --transport http kleenestar https://<installation>/kleenestar/kleenestar.mcp/api/1/mcp --header "Authorization: Bearer <token>"
```

Changing content needs `Plugins:kleenestar.mcp:AllowWrites` set to `true` as well. *Settings → MCP* shows what is in effect.

## For Developers

| Path                                    | Content
|-----------------------------------------|--------------------------------------------------------------
| `src/KleeneStar.Mcp/WebMcp`             | Protocol (`McpServer`), tool contract, arguments, confirmations, rate limit, settings
| `src/KleeneStar.Mcp/WebTool`            | The tools: reading, structure, writing, critical
| `src/KleeneStar.Mcp/WebManager`         | The catalog of tools, structure sources and creators of further kinds
| `src/KleeneStar.Mcp/WWW`                | The endpoint and the settings page
| `src/KleeneStar.Mcp.Test`               | Tests against an in-memory database
| `docs/kleenestar.mcp.md`                | Concept and behaviour in detail

The plugin references **KleeneStar.Core** by relative path, so the repositories are cloned side by side. It needs a **WebExpress.WebCore** package with `RequestHeaderFields.GetValue`.

```
dotnet build KleeneStar.Mcp/src/KleeneStar.Mcp.Test
KleeneStar.Mcp/src/KleeneStar.Mcp.Test/bin/Debug/net11.0/KleeneStar.Mcp.Test.exe
```

## Legal & Licensing

**KleeneStar.Mcp** is released under the `MIT License`, a permissive open-source license that allows reuse, modification, and distribution with minimal restrictions. You're free to use **KleeneStar** in personal, academic, or commercial projects, just include the original copyright notice.

The system is designed to be GDPR-compliant:
- No tracking
- No monetization
- No hidden dependencies
- Full transparency and infrastructure control

**KleeneStar** respects your data and your autonomy. It's built for clarity, not surveillance.

## Contributing

We welcome contributions in many areas:
- Tools for further plugins (C#)
- Tests with further MCP clients
- Documentation and onboarding flows

Feel free to fork the repository, open issues, or submit pull requests. For larger contributions, please reach out via kleenestar.project@gmail.com.

# AI transparency notice

Parts of this software, its documentation, and its assets were created with the assistance of AI-based tools, including large language models. AI-assisted contributions are reviewed by the project maintainer before they are included.

---

Become part of the **KleeneStar** community and contribute to a modular, open-source future.
