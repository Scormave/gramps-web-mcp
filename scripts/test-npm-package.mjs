// Checks the npm launcher with a stand-in for the server, the order in which the packages are
// published, and that every list of platforms agrees.
// scripts/smoke-test.py npm tries the packed packages with the real server.
// Usage: node --test scripts/test-npm-package.mjs
import { chmodSync, cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import assert from "node:assert/strict";

const root = new URL("../", import.meta.url);
const read = path => readFileSync(new URL(path, root), "utf8");
const manifest = JSON.parse(read("npm/package.json"));
const platform = `${process.platform}-${process.arch}`;
const folder = mkdtempSync(join(tmpdir(), "npm-launcher-"));
after(() => rmSync(folder, { recursive: true, force: true }));

// gramps-web-mcp as npm installs it, with a shell script as the platform's server or none.
function install(name, server) {
  const modules = join(folder, name, "node_modules");
  const launcher = join(modules, "gramps-web-mcp");
  mkdirSync(launcher, { recursive: true });
  for (const file of ["package.json", "launcher.js"]) {
    cpSync(new URL(`npm/${file}`, root), join(launcher, file));
  }
  if (server) {
    const binary = join(modules, "@scormave", `gramps-web-mcp-${platform}`, "GrampsWeb.Mcp");
    mkdirSync(join(binary, ".."), { recursive: true });
    writeFileSync(binary, `#!/bin/sh\n${server}\n`);
    chmodSync(binary, 0o755);
  }
  return join(launcher, "launcher.js");
}

function start(launcher, { args = [], preload } = {}) {
  const child = spawn(process.execPath, [...(preload ? ["--require", preload] : []), launcher, ...args]);
  const output = { stdout: "", stderr: "" };
  for (const stream of ["stdout", "stderr"]) {
    child[stream].setEncoding("utf8").on("data", text => { output[stream] += text; });
  }
  const closed = once(child, "close").then(([code, signal]) => ({ code, signal, ...output }));
  return { child, closed };
}

const posix = { skip: process.platform === "win32" && "the stand-in is a shell script" };

test("stdin, stdout, stderr, arguments and the exit code pass through", posix, async () => {
  const { child, closed } = start(install("pass", 'echo "$@" >&2; cat; exit 7'), { args: ["--health-check", "a b"] });
  child.stdin.end('{"id":1}\n');
  assert.deepEqual(await closed, { code: 7, signal: null, stdout: '{"id":1}\n', stderr: "--health-check a b\n" });
});

for (const signal of ["SIGTERM", "SIGINT"]) {
  test(`${signal} reaches the server`, posix, async () => {
    const { child, closed } = start(install(signal, `trap 'echo stopped; exit 0' ${signal.slice(3)}
echo ready
while :; do sleep 0.05; done`));
    await once(child.stdout, "data");
    child.kill(signal);
    const { code, stdout } = await closed;
    assert.deepEqual([code, stdout], [0, "ready\nstopped\n"]);
  });
}

test("a server that a signal ended ends the launcher the same way", posix, async () => {
  const { closed } = start(install("killed", "kill -KILL $$"));
  assert.equal((await closed).signal, "SIGKILL");
});

test("a missing platform package is explained on stderr", async () => {
  const { code, stdout, stderr } = await start(install("missing")).closed;
  assert.deepEqual([code, stdout], [1, ""]);
  assert.match(stderr, platform in platforms ? /is not installed.*--omit=optional/ : /there is no build/);
});

test("a platform without a build is sent to Docker", async () => {
  const preload = join(folder, "freebsd.cjs");
  writeFileSync(preload, 'Object.defineProperty(process, "platform", { value: "freebsd" });');
  const { code, stdout, stderr } = await start(install("freebsd"), { preload }).closed;
  assert.deepEqual([code, stdout], [1, ""]);
  assert.match(stderr, /no build for freebsd-\w+\. Use the Docker image/);
});

// npm and curl are stand-ins: npm records what is published, curl finds only that on the registry.
test("the package users install is published last, and a repeated run skips what is there", posix, async () => {
  const bin = join(folder, "publish");
  mkdirSync(bin);
  const log = join(bin, "log");
  writeFileSync(log, "");
  const scripts = {
    npm: `basename "$2" -1.2.3.tgz | sed s/^scormave-// >> "${log}"`,
    curl: `for url; do :; done; name=\${url%/1.2.3}; name=\${name##*/}; name=\${name#*%2f}
grep -qx "$name" "${log}" && printf 200 || printf 404`
  };
  for (const [name, script] of Object.entries(scripts)) {
    writeFileSync(join(bin, name), `#!/bin/sh\n${script}\n`, { mode: 0o755 });
  }
  const names = Object.keys(manifest.optionalDependencies).map(name => name.replace("@scormave/", ""));
  names.forEach(name => writeFileSync(join(bin, `scormave-${name}-1.2.3.tgz`), ""));
  const publish = async () => {
    const child = spawn(new URL("scripts/publish-npm.sh", root).pathname, [bin, "1.2.3"],
      { env: { ...process.env, PATH: `${bin}:${process.env.PATH}` }, stdio: "inherit" });
    assert.equal((await once(child, "close"))[0], 0);
    return readFileSync(log, "utf8").trim().split("\n");
  };
  const published = await publish();
  assert.deepEqual(published.slice(0, 5).sort(), names.sort());
  assert.deepEqual(published.slice(5), ["gramps-web-mcp"]);
  assert.deepEqual(await publish(), published);
});

const systems = { osx: "darwin", linux: "linux", win: "win32" };
const platforms = Object.fromEntries([...read(".github/workflows/release-assets.yml").matchAll(/- rid: (\w+)-(\w+)/g)]
  .map(([, system, cpu]) => [`${systems[system]}-${cpu}`, `${system}-${cpu}`]));

test("each platform of a release has its npm package", () => {
  assert.deepEqual(Object.keys(manifest.optionalDependencies).sort(),
    Object.keys(platforms).map(name => `@scormave/gramps-web-mcp-${name}`).sort());
  const packed = [...read("scripts/pack-npm.py").matchAll(/"(\w+-\w+)": \("(\w+)", "(\w+)"\)/g)]
    .map(([, rid, system, cpu]) => [`${system}-${cpu}`, rid]);
  assert.deepEqual(Object.fromEntries(packed), platforms);
});

test("the package names the server as the MCP Registry does", () => {
  const server = JSON.parse(read("server.json"));
  assert.equal(manifest.mcpName, server.name);
  assert.equal(manifest.description, server.description);
});
