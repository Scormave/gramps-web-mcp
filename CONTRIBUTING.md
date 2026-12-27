# Contributing

Thank you for your interest in contributing to gramps-web-mcp.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

## Getting started

```bash
git clone https://github.com/Scormave/gramps-web-mcp.git
cd gramps-web-mcp
./run-local-server.sh   # HTTP transport on http://127.0.0.1:8080 (demo server)
```

## Running tests

```bash
dotnet test
```

Contract tests only:

```bash
dotnet test --filter "Category=Contract"
```

Integration tests against a real Gramps Web server in Docker (skipped
without the variable; CI runs them on every pull request):

```bash
GRAMPS_INTEGRATION_TESTS=true dotnet test GrampsWeb.Mcp.IntegrationTests
```

Coverage of the server code, as CI reports it (needs Python 3):

```bash
dotnet test --collect "Code Coverage;Format=cobertura" --results-directory TestResults/coverage
python3 scripts/coverage-summary.py TestResults/coverage
```

CI fails when line coverage drops below the minimum set in
`.github/workflows/ci.yml`.

Lint of the tool definitions, as CI runs it (needs Node.js 22 or later):

```bash
dotnet build GrampsWeb.Mcp -c Release
npm ci --prefix scripts/tdqs --ignore-scripts
./scripts/lint-tools.sh
```

It runs the checks of Glama's TDQS that need no model, such as parameters
without a description, and fails on any error or warning.

Test of the change card's script, after a change to
`GrampsWeb.Mcp/Resources/ChangeCard.html` or its texts (Node.js only):

```bash
node --test scripts/test-change-card.mjs
```

## Translations of the change card

Corrections to the card's German, Spanish, French, Brazilian Portuguese or
Russian texts are welcome, and so are new languages: each is one JSON file in
`GrampsWeb.Mcp/Resources/CardLanguages`. See
[Change card texts](GrampsWeb.Mcp/docs/DEVELOPER_GUIDE.md#change-card-texts).

## Development guide

See [GrampsWeb.Mcp/docs/DEVELOPER_GUIDE.md](GrampsWeb.Mcp/docs/DEVELOPER_GUIDE.md) for:

- Project conventions (naming, tool signatures, error handling)
- How to add new tools, models, formatters, and Flexible* input types
- Update semantics for write tools (omit vs empty list)
- Testing strategy and fixture files

Additional reference:

- [Architecture](GrampsWeb.Mcp/docs/ARCHITECTURE.md)
- [Tool catalog](GrampsWeb.Mcp/docs/TOOL_CATALOG.md)
- [API inventory](GrampsWeb.Mcp/docs/API_INVENTORY.md)
- [Data model](GrampsWeb.Mcp/docs/DATA_MODEL.md)

## Pull requests

1. Fork the repository and create a feature branch from `main`.
2. Make focused changes with tests where appropriate.
3. Run `dotnet test` and ensure all tests pass.
4. Update documentation if you change tool behavior, API usage, or configuration.
5. If you add, remove, or replace a NuGet package in `GrampsWeb.Mcp`, update
   `THIRD-PARTY-NOTICES.txt` with the package and its license; the test suite
   checks the package names.
6. Open a pull request with a clear description of the change and why it is needed.

## Vendored API spec

`apispec.yaml` at the repository root is the upstream Gramps Web OpenAPI spec.
Do not edit it in place. When the upstream spec changes, replace the file
wholesale from Gramps Web and update `GrampsWeb.Mcp.Tests/Contract/swagger-dto-map.json`
if DTO mappings change.

## Code of conduct

This project follows the [Contributor Covenant Code of Conduct](CODE_OF_CONDUCT.md).
By participating, you agree to uphold it.
