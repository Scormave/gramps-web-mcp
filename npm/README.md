# Gramps Web MCP

An [MCP](https://modelcontextprotocol.io) server that gives AI agents
structured access to a [Gramps Web](https://www.grampsweb.org) family tree:
search and read people, families, events, places, sources and media, and, unless
you turn editing off, add and change them.

This package runs the server without Docker or .NET. It needs Node.js 18 or
newer and Gramps Web 26.10.0 or newer.

## Set up a client

Most MCP clients take this entry:

```json
{
  "mcpServers": {
    "gramps-web": {
      "command": "npx",
      "args": ["-y", "gramps-web-mcp@latest"],
      "env": {
        "GRAMPS_API_URL": "https://your-gramps.example.com",
        "GRAMPS_USERNAME": "your-user",
        "GRAMPS_PASSWORD": "your-password",
        "GRAMPS_TREE_ID": "your-tree-id"
      }
    }
  }
}
```

On Windows, a client that cannot start `npx` itself needs `"command": "cmd"` and
`"args": ["/c", "npx", "-y", "gramps-web-mcp@latest"]`.

- The first start downloads the server for your platform, about 45 MB, which can
  take longer than the client waits. Start the client again, or run
  `npx -y gramps-web-mcp@latest --health-check` once before: it downloads the
  server and ends with a line that starts with `skipped`.
- `@latest` follows new releases. To stay on one, name it, such as
  `gramps-web-mcp@x.y.z`.
- Gramps Web shows the tree ID under **Settings → System Information**.
- Give the agent a Gramps Web account of its own, with
  [the role it needs](https://github.com/Scormave/gramps-web-mcp/blob/main/GrampsWeb.Mcp/docs/AI_SAFETY.md#choose-the-account).
- `"GRAMPS_READ_ONLY": "true"` in `env` turns editing off. All settings are in
  [Configuration](https://github.com/Scormave/gramps-web-mcp/blob/main/GrampsWeb.Mcp/docs/CONFIGURATION.md).

For Claude Desktop, the
[extension](https://github.com/Scormave/gramps-web-mcp#claude-desktop) is
simpler: it has a form for the settings and needs no Node.js.

## Platforms

macOS (Apple silicon and Intel), Windows (x64) and Linux (x64 and arm64, with
glibc and ICU). On Alpine or another platform, use the
[Docker image](https://github.com/Scormave/gramps-web-mcp#docker).

npm installs only the package of your platform, `@scormave/gramps-web-mcp-…`.
It holds the same binary as the
[GitHub release](https://github.com/Scormave/gramps-web-mcp/releases) of that
version.

## More

[What to ask](https://github.com/Scormave/gramps-web-mcp#what-to-ask),
[documentation](https://github.com/Scormave/gramps-web-mcp/tree/main/GrampsWeb.Mcp/docs),
[using AI safely](https://github.com/Scormave/gramps-web-mcp/blob/main/GrampsWeb.Mcp/docs/AI_SAFETY.md),
[changelog](https://github.com/Scormave/gramps-web-mcp/blob/main/CHANGELOG.md),
[issues](https://github.com/Scormave/gramps-web-mcp/issues) and the
[privacy policy](https://github.com/Scormave/gramps-web-mcp/blob/main/PRIVACY.md).

License: AGPL-3.0-or-later. The server contains third-party components, listed
in `THIRD-PARTY-NOTICES.txt`.
