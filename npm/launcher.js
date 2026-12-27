#!/usr/bin/env node
// Starts the server binary from the package of this computer's platform. stdin, stdout and stderr
// are the client's own, so the MCP messages do not pass through Node.js.
"use strict";

const { spawn } = require("node:child_process");
const { optionalDependencies } = require("./package.json");

const DOCKER = "Use the Docker image instead: https://github.com/Scormave/gramps-web-mcp#docker";

function fail(message) {
  // stdout belongs to MCP.
  console.error(`gramps-web-mcp: ${message}`);
  process.exit(1);
}

function findBinary() {
  const platform = `${process.platform}-${process.arch}`;
  const name = `@scormave/gramps-web-mcp-${platform}`;
  if (!(name in optionalDependencies)) {
    fail(`there is no build for ${platform}. ${DOCKER}`);
  }
  try {
    return require.resolve(`${name}/GrampsWeb.Mcp${process.platform === "win32" ? ".exe" : ""}`);
  } catch {
    const musl = process.platform === "linux" && !process.report.getReport().header.glibcVersionRuntime;
    return fail(musl
      ? `the build for ${platform} needs glibc, which this system does not have. ${DOCKER}`
      : `the package ${name} is not installed. npm leaves it out when optional dependencies are off ` +
        "(--omit=optional); install gramps-web-mcp again with them.");
  }
}

const server = spawn(findBinary(), process.argv.slice(2), { stdio: "inherit" });
server.on("error", error => fail(`cannot start the server: ${error.message}`));

const signals = ["SIGINT", "SIGTERM", "SIGHUP"];
for (const signal of signals) {
  process.on(signal, () => server.kill(signal));
}

server.on("exit", (code, signal) => {
  if (signal) {
    // End the same way as the server did.
    signals.forEach(name => process.removeAllListeners(name));
    process.kill(process.pid, signal);
  } else {
    process.exit(code);
  }
});
